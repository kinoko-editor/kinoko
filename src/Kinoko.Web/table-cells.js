import { Extension } from "@tiptap/core"
import { Plugin, Selection, TextSelection } from "@tiptap/pm/state"
import { CellSelection, TableMap, deleteCellSelection, selectedRect } from "@tiptap/pm/tables"
import { Fragment } from "@tiptap/pm/model"
import { borderCss } from "./kinoko-settings.js"
import { buildTable, cellText, overlaps, readGrid, settle } from "./kinoko-table.js"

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

// 選択範囲が表の1つのセルに収まっているか、複数のセルを選んでいる場合だけ、表の範囲を返す。
export function selectedCells(state) {
  const { selection } = state
  if (selection instanceof CellSelection) return selectedRect(state)
  const { $from, $to } = selection
  for (let depth = $from.sharedDepth($to.pos); depth > 0; depth--)
    if (/cell$/.test($from.node(depth).type.spec.tableRole)) return selectedRect(state)
  return null
}

export function copyCells(state) {
  const { table, top, bottom, left, right } = selectedRect(state)
  const { rows, merges } = readGrid(table)
  // 結合で隠れた値は画面に見えないため、コピーする内容に含めない。
  const isHidden = (r, c) => merges.some(merge => r >= merge.top && r <= merge.bottom && c >= merge.left && c <= merge.right &&
    (r !== merge.top || c !== merge.left))
  return formatCells(rows.slice(top, bottom).map((row, r) =>
    row.cells.slice(left, right).map(({ content }, c) => isHidden(top + r, left + c) ? "" : cellText(content))))
}

// 表のセルでは、改行を強制改行で表す。
function inline(schema, value) {
  return value.split("\n").flatMap((line, i) => [
    ...i ? [schema.nodes.hardBreak.create()] : [], ...line ? [schema.text(line)] : []
  ])
}

// 表を置き換え、指定したセルにカーソルを置く。endがあれば、そのセルまでを選ぶ。
export function replaceTable(tr, position, old, table, [row, column], end) {
  tr.replaceWith(position, position + old.nodeSize, table)
  const map = TableMap.get(table)
  const at = (r, c) => position + 1 + map.map[Math.min(r, map.height - 1) * map.width + Math.min(c, map.width - 1)]
  return tr.setSelection(end ? CellSelection.create(tr.doc, at(row, column), at(...end))
    : Selection.near(tr.doc.resolve(at(row, column) + 1)))
}

/**
 * 表の中への貼り付けを1回の変更にまとめる。足りない行と列は増やし、セルの書式は変えない。
 * 表の中でなければnull、表が大きくなりすぎる場合はtooLarge、結合したセルに重なる場合はmergedを返す。
 * looksは、表計算ソフトの書式。{ styles, merges, heights, widths }で、位置は貼り付ける範囲の左上から数える。
 */
export function pasteCells(state, text, looks, createId) {
  const area = selectedCells(state)
  if (!area) return null
  const { selection, schema, tr } = state
  const isRange = selection instanceof CellSelection
  const values = parseCells(text)
  const columns = Math.max(...values.map(row => row.length))
  const isSingle = values.length === 1 && columns === 1
  if (!isRange && isSingle && !looks) {
    const [[value]] = values
    if (!value.includes("\n")) return { transaction: value ? tr.insertText(value) : tr }
    const nodes = inline(schema, value)
    const end = selection.from + nodes.reduce((size, node) => size + node.nodeSize, 0)
    tr.replaceWith(selection.from, selection.to, nodes)
    return { transaction: tr.setSelection(Selection.near(tr.doc.resolve(end), -1)) }
  }

  const { table, tableStart, map, top, left } = area
  // 選択範囲が貼り付ける内容のちょうど整数倍なら、Excelと同じく繰り返して埋める。
  const repeats = isRange && !looks?.merges.length && (area.bottom - top) % values.length === 0 && (area.right - left) % columns === 0
  const bottom = repeats ? area.bottom : top + values.length
  const right = repeats ? area.right : left + columns
  const height = Math.max(map.height, bottom)
  const width = Math.max(map.width, right)
  if (height * width > maxCells) return { tooLarge: true }

  const grid = readGrid(table)
  const range = { top, left, bottom: bottom - 1, right: right - 1 }
  const touched = grid.merges.filter(merge => overlaps(merge, range))
  // 隠れた値を気付かないまま変えないよう、1つの値だけを表示中のセルへ入れる場合を除いて断る。
  if (touched.length && !isSingle) return { merged: true }
  const isHidden = (r, c) => touched.some(merge => overlaps(merge, { top: r, left: c, bottom: r, right: c }) && (r !== merge.top || c !== merge.left))

  const [header] = grid.rows
  const rows = Array.from({ length: height }, (_, r) => {
    const row = grid.rows[r] ?? { isHeader: false, height: null, cells: [] }
    const cells = Array.from({ length: width }, (_, c) => {
      // 増やした行も、列の配置に合わせる。
      const old = row.cells[c] ?? { content: null, align: header.cells[c]?.align ?? null, style: r || !grid.id ? null : header.cells[0].style }
      const isInside = r >= top && r < bottom && c >= left && c < right && !isHidden(r, c)
      const value = isInside ? values[(r - top) % values.length][(c - left) % columns] : undefined
      const style = isInside && looks ? looks.styles[(r - top) % values.length]?.[(c - left) % columns] ?? null : old.style
      if (old.content && value === undefined) return old
      return { ...old, style, content: Fragment.from(schema.nodes.paragraph.create(null, inline(schema, value ?? ""))) }
    })
    return { ...row, cells, height: looks && r >= top && r < bottom && looks.heights[r - top] || row.height }
  })
  let next = { ...grid, rows, widths: width === map.width ? grid.widths : null }
  if (looks) {
    // 見出しは行全体で1つの書式を使う。
    if (top === 0) rows[0].cells = rows[0].cells.map(cell => ({ ...cell, style: looks.styles[0]?.[0] ?? null }))
    next.merges = [...grid.merges, ...looks.merges.map(merge => ({
      top: merge.top + top, left: merge.left + left, bottom: merge.bottom + top, right: merge.right + left
    })).filter(merge => merge.top > 0)]
    if (left === 0 && right === width && looks.widths) next.widths = looks.widths
    next = settle(next, createId)
  }
  // 先頭のセルに戻し、元に戻したときもカーソルが同じ場所に残るようにする。
  return { transaction: replaceTable(tr, tableStart - 1, table, buildTable(next), [top, left]) }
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
      const border = borderCss(selectedRect(view.state).table.attrs.kinoko?.border)
      for (const cell of dom.querySelectorAll("td,th")) {
        cell.removeAttribute("title")
        if (border) cell.style.border = border
      }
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
