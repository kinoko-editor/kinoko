import { Extension } from "@tiptap/core"
import { Plugin, Selection, TextSelection } from "@tiptap/pm/state"
import { CellSelection, TableMap, deleteCellSelection, selectedRect } from "@tiptap/pm/tables"

// 表が大きすぎると、貼り付けた後の入力が重くなる。
export const maxCells = 10000

/**
 * Excelなどがコピーしたタブ区切りの文字を、行と列に分ける。
 * 改行やタブを含むセルは「"」で囲まれ、中の「"」は2つになる。囲みでない「"」は文字として残す。
 */
export function parseCells(text) {
  const source = text.replace(/\r\n?/g, "\n").replace(/\n$/, "")
  const quoted = /"([^"]*(?:""[^"]*)*)"(?=[\t\n]|$)/y
  const plain = /[^\t\n]*/y
  const rows = [[]]
  let position = 0
  while (true) {
    quoted.lastIndex = plain.lastIndex = position
    const match = quoted.exec(source)
    const isQuoted = match && /[\t\n]|""/.test(match[1])
    const raw = isQuoted ? match[0] : plain.exec(source)[0]
    rows.at(-1).push(isQuoted ? match[1].replaceAll('""', '"') : raw)
    position += raw.length
    if (position >= source.length) return rows
    if (source[position++] === "\n") rows.push([])
  }
}

export function formatCells(rows) {
  return rows.map(row => row.map(value =>
    /^"|[\t\r\n]/.test(value) ? `"${value.replaceAll('"', '""')}"` : value).join("\t")).join("\r\n")
}

function cellText(cell) {
  return cell.textBetween(0, cell.content.size, "\n", leaf =>
    leaf.type.name === "hardBreak" ? "\n" : leaf.attrs.alt ?? "")
}

// 選択範囲が表の1つのセルに収まっているか、複数のセルを選んでいる場合だけ、表の範囲を返す。
function selectedCells(state) {
  const { selection } = state
  if (selection instanceof CellSelection) return selectedRect(state)
  const { $from, $to } = selection
  for (let depth = $from.sharedDepth($to.pos); depth > 0; depth--)
    if (/cell$/.test($from.node(depth).type.spec.tableRole)) return selectedRect(state)
  return null
}

export function copyCells(state) {
  const { table, top, bottom, left, right } = selectedRect(state)
  return formatCells(table.content.content.slice(top, bottom).map(row => row.content.content.slice(left, right).map(cellText)))
}

// 表のセルでは、改行を強制改行で表す。
function inline(schema, value) {
  return value.split("\n").flatMap((line, i) => [
    ...i ? [schema.nodes.hardBreak.create()] : [], ...line ? [schema.text(line)] : []
  ])
}

/**
 * 表の中への貼り付けを1回の変更にまとめる。足りない行と列は増やし、セルの書式は変えない。
 * 表の中でなければnull、表が大きくなりすぎる場合はtooLargeを返す。
 */
export function pasteCells(state, text) {
  const area = selectedCells(state)
  if (!area) return null
  const { selection, schema, tr } = state
  const isRange = selection instanceof CellSelection
  const values = parseCells(text)
  const columns = Math.max(...values.map(row => row.length))
  if (!isRange && values.length === 1 && columns === 1) {
    const [[value]] = values
    if (!value.includes("\n")) return { transaction: value ? tr.insertText(value) : tr }
    const nodes = inline(schema, value)
    const end = selection.from + nodes.reduce((size, node) => size + node.nodeSize, 0)
    tr.replaceWith(selection.from, selection.to, nodes)
    return { transaction: tr.setSelection(Selection.near(tr.doc.resolve(end), -1)) }
  }

  const { table, tableStart, map, top, left } = area
  // 選択範囲が貼り付ける内容のちょうど整数倍なら、Excelと同じく繰り返して埋める。
  const repeats = isRange && (area.bottom - top) % values.length === 0 && (area.right - left) % columns === 0
  const bottom = repeats ? area.bottom : top + values.length
  const right = repeats ? area.right : left + columns
  const height = Math.max(map.height, bottom)
  const width = Math.max(map.width, right)
  if (height * width > maxCells) return { tooLarge: true }

  const rows = Array.from({ length: height }, (_, r) => {
    const row = table.maybeChild(r)
    const cells = Array.from({ length: width }, (_, c) => {
      const old = row?.maybeChild(c)
      const value = r >= top && r < bottom && c >= left && c < right
        ? values[(r - top) % values.length][(c - left) % columns] : undefined
      if (old && value === undefined) return old
      const type = old?.type ?? (r ? schema.nodes.tableCell : table.firstChild.lastChild.type)
      // 増やした行も、列の配置に合わせる。
      const attrs = old?.attrs ?? { align: table.firstChild.maybeChild(c)?.attrs.align ?? null }
      return type.create(attrs, schema.nodes.paragraph.create(null, inline(schema, value ?? "")))
    })
    return schema.nodes.tableRow.create(row?.attrs, cells)
  })
  const next = table.type.create(table.attrs, rows)
  tr.replaceWith(tableStart - 1, tableStart - 1 + table.nodeSize, next)
  // 先頭のセルに戻し、元に戻したときもカーソルが同じ場所に残るようにする。
  const first = tableStart + TableMap.get(next).positionAt(top, left, next)
  return { transaction: tr.setSelection(Selection.near(tr.doc.resolve(first + 1))) }
}

export const TableCells = Extension.create({
  name: "tableCells",
  addProseMirrorPlugins() {
    const copy = (view, event) => {
      if (!(view.state.selection instanceof CellSelection)) return false
      event.preventDefault()
      const { dom } = view.serializeForClipboard(view.state.selection.content())
      // Excelが、セルの中の改行を別の行に分けないようにする。
      for (const lineBreak of dom.querySelectorAll("br")) lineBreak.setAttribute("style", "mso-data-placement:same-cell")
      for (const paragraph of dom.querySelectorAll("p")) paragraph.replaceWith(...paragraph.childNodes)
      event.clipboardData.clearData()
      event.clipboardData.setData("text/plain", copyCells(view.state))
      event.clipboardData.setData("text/html", dom.innerHTML)
      return true
    }
    // 複数のセルを選んでいる間は画面上の文字の選択がなく、WebKitがコピーを無効とみなすことがある。
    const enable = (view, event) => {
      if (view.state.selection instanceof CellSelection) event.preventDefault()
      return false
    }
    return [new Plugin({
      props: {
        handleDOMEvents: {
          beforecopy: enable,
          beforecut: enable,
          copy,
          cut(view, event) {
            if (!copy(view, event)) return false
            deleteCellSelection(view.state, view.dispatch)
            return true
          }
        },
        // 標準の処理は選んだセルをすべて空にする。日本語の変換と同じく、最後に選んだセルだけを置き換える。
        handleTextInput(view, from, to, text) {
          const { selection, tr } = view.state
          if (!(selection instanceof CellSelection)) return false
          const { $from, $to } = selection.ranges[0]
          view.dispatch(tr.setSelection(TextSelection.between($from, $to)).insertText(text))
          return true
        }
      }
    })]
  }
})

// 複数のセルを選んでいるときは、最初に選んだセルの先頭を表示位置として使う。
export function textRange(selection) {
  if (!(selection instanceof CellSelection)) return { from: selection.from, to: selection.to }
  const position = selection.$anchorCell.pos + 2
  return { from: position, to: position }
}

// 行や列の数が変わると、同じセルでも文書の中の位置がずれる。表の中では、何番目の行と列かでカーソルの場所を表す。
export function cellPlace(state) {
  if (!selectedCells(state)) return null
  const { from, to } = textRange(state.selection)
  if (from !== to) return null
  const $from = state.doc.resolve(from)
  return { path: Array.from({ length: $from.depth }, (_, depth) => $from.index(depth)), offset: $from.parentOffset }
}

export function cellPosition(doc, { path, offset }) {
  let node = doc
  let position = 0
  for (const wanted of path) {
    if (!node.childCount || node.isTextblock) break
    const index = Math.min(wanted, node.childCount - 1)
    for (let i = 0; i < index; i++) position += node.child(i).nodeSize
    node = node.child(index)
    position++
  }
  return position + Math.min(offset, node.content.size)
}
