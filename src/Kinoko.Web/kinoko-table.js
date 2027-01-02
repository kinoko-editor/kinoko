import { Fragment } from "@tiptap/pm/model"
import { borderCss, cellName, countCells, hashTable, readTable, rangeName, styleCss, writeBlock } from "./kinoko-settings.js"

// 表を、結合で隠れたセルも含む行と列の格子として扱う。行は見出しを0とする。
// 編集画面の表では、結合した左上のセルが隠れたセルの値と書式を持つ。

const comment = /^ {0,3}(<!--[ \t]*kinoko-table)\b([\s\S]*?)-->[ \t]*$/

function sortKeys(value) {
  if (Array.isArray(value)) return value.map(sortKeys)
  if (typeof value !== "object" || value === null) return value
  return Object.fromEntries(Object.keys(value).sort().map(key => [key, sortKeys(value[key])]))
}

export function isSame(a, b) { return JSON.stringify(sortKeys(a ?? null)) === JSON.stringify(sortKeys(b ?? null)) }
function isEmpty(style) { return !style || !Object.keys(style).length }
function isInside(range, row, column) { return row >= range.top && row <= range.bottom && column >= range.left && column <= range.right }
export function overlaps(a, b) { return a.top <= b.bottom && b.top <= a.bottom && a.left <= b.right && b.left <= a.right }
export function contains(a, b) { return a.top <= b.top && a.left <= b.left && a.bottom >= b.bottom && a.right >= b.right }

export function readGrid(table) {
  const { schema } = table.type
  const empty = Fragment.from(schema.nodes.paragraph.create())
  const rows = table.content.content.map(row => ({
    isHeader: row.firstChild?.type.name === "tableHeader", height: row.attrs.height ?? null, cells: []
  }))
  const merges = []
  table.forEach((row, _, r) => {
    let c = 0
    row.forEach(cell => {
      while (rows[r].cells[c]) c++
      const { align, style, hidden, rowspan, colspan } = cell.attrs
      const bottom = Math.min(r + rowspan, rows.length)
      for (let y = r; y < bottom; y++) {
        for (let x = c; x < c + colspan; x++) {
          const old = hidden?.find(item => item.row === y - r && item.column === x - c)
          rows[y].cells[x] = y === r && x === c ? { content: cell.content, align, style: style ?? null }
            : { content: old?.content ? Fragment.fromJSON(schema, old.content) : empty, align: rows[0].cells[x]?.align ?? null, style: old?.style ?? null }
        }
      }
      if (bottom - r > 1 || colspan > 1) merges.push({ top: r, left: c, bottom: bottom - 1, right: c + colspan - 1 })
      c += colspan
    })
  })
  const { id = null, comment = null, widths = null, border = null } = table.attrs.kinoko ?? {}
  return { schema, attrs: table.attrs, id, comment, widths, border, rows, merges }
}

export function width(grid) { return Math.max(...grid.rows.map(row => row.cells.length)) }
export function cellText(content) { return content.textBetween(0, content.size, "\n", leaf => leaf.type.name === "hardBreak" ? "\n" : leaf.attrs.alt ?? "") }

/** 結合した範囲で隠れている値。空欄は含めない。 */
export function hiddenValues(grid, range) {
  const values = []
  for (let r = range.top; r <= range.bottom; r++) {
    for (let c = range.left; c <= range.right; c++) {
      const text = cellText(grid.rows[r].cells[c].content)
      if ((r !== range.top || c !== range.left) && text) values.push({ name: cellName(r - 1, c), text })
    }
  }
  return values
}

export function buildTable(grid) {
  const { schema, rows, merges } = grid
  const covered = new Map()
  for (const merge of merges)
    for (let r = merge.top; r <= merge.bottom; r++)
      for (let c = merge.left; c <= merge.right; c++) covered.set(`${r},${c}`, merge)
  const nodes = rows.map(({ isHeader, height, cells }, r) => schema.nodes.tableRow.create({ height }, cells.flatMap(({ content, align, style }, c) => {
    const merge = covered.get(`${r},${c}`)
    if (merge && (merge.top !== r || merge.left !== c)) return []
    const attrs = { align, style: isEmpty(style) ? null : style }
    if (merge) {
      const hidden = []
      for (let y = merge.top; y <= merge.bottom; y++) {
        for (let x = merge.left; x <= merge.right; x++) {
          const cell = rows[y].cells[x]
          if (y === r && x === c || !cellText(cell.content) && isEmpty(cell.style)) continue
          hidden.push({ row: y - r, column: x - c, content: cell.content.toJSON(), style: isEmpty(cell.style) ? null : cell.style })
        }
      }
      Object.assign(attrs, { rowspan: merge.bottom - r + 1, colspan: merge.right - c + 1, hidden: hidden.length ? hidden : null })
    }
    return schema.nodes[isHeader ? "tableHeader" : "tableCell"].create(attrs, content)
  })))
  const { id, comment, widths, border } = grid
  return schema.nodes.table.create({ ...grid.attrs, kinoko: id ? { id, comment, widths, border } : null }, nodes)
}

function hasSettings({ widths, border, rows, merges }) {
  return !!widths || !!border || merges.length > 0 || rows.some(row => row.height || row.cells.some(cell => !isEmpty(cell.style)))
}

/** 書式の有無に合わせて、表の名前を付けるか外す。利用者が付けた名前は残す。createIdは重複しない名前を返す。 */
export function settle(grid, createId) {
  if (hasSettings(grid)) return grid.id ? grid : { ...grid, id: createId(), comment: null }
  return /^table-\d+$/.test(grid.id ?? "") ? { ...grid, id: null, comment: null } : grid
}

// 同じ書式のセルを、できるだけ大きい長方形にまとめる。
function groupStyles(rows) {
  const keys = rows.map(row => row.cells.map(({ style }) => isEmpty(style) ? "" : JSON.stringify(sortKeys(style))))
  const result = {}
  rows.forEach((row, top) => row.cells.forEach(({ style }, left) => {
    const key = keys[top][left]
    if (!key) return
    let [bottom, right] = [top, left]
    while (keys[top][right + 1] === key) right++
    while (keys[bottom + 1]?.slice(left, right + 1).every(other => other === key)) bottom++
    for (let r = top; r <= bottom; r++) keys[r].fill("", left, right + 1)
    result[rangeName({ top, left, bottom, right })] = style
  }))
  return result
}

function describe(grid, hash) {
  const [header, ...data] = grid.rows
  const heights = Object.fromEntries(data.flatMap(({ height }, i) => height ? [[i + 1, height]] : []))
  const styles = groupStyles(data)
  const merges = grid.merges.map(merge => rangeName({ ...merge, top: merge.top - 1, bottom: merge.bottom - 1 }))
  return {
    v: 1, id: grid.id, sourceSha256: hash,
    ...grid.widths && { widthPct: grid.widths },
    ...Object.keys(heights).length && { minHeightPx: heights },
    ...grid.border && { border: grid.border },
    ...!isEmpty(header.cells[0]?.style) && { header: header.cells[0].style },
    ...Object.keys(styles).length && { styles },
    ...merges.length && { merge: merges }
  }
}

// 書き方の違いを除いて比べられるよう、セルごとの指定に直す。
function expand(key, value, columns, rows) {
  if (key === "merge") return value?.toSorted()
  if (key !== "styles" || !value) return value
  const json = JSON.stringify({ v: 1, id: "a", sourceSha256: "0".repeat(64), styles: value })
  return Object.fromEntries(readTable(json, columns, rows).styles)
}

// 変わっていない設定は元の書き方を残し、差分を小さくする。
function writeSettings(grid, hash) {
  const next = describe(grid, hash)
  const match = grid.comment && comment.exec(grid.comment)
  if (!match) return writeBlock("kinoko-table", next)
  const old = JSON.parse(match[2])
  const [columns, rows] = [width(grid), grid.rows.length - 1]
  const keeps = key => {
    try {
      return isSame(expand(key, old[key], columns, rows), expand(key, next[key], columns, rows))
    } catch {
      // 行や列が減ると、以前の範囲が表の外になることがある。
      return false
    }
  }
  const keys = ["v", "id", "widthPct", "minHeightPx", "border", "header", "styles", "merge"]
  const kept = keys.filter(keeps)
  const replaced = grid.comment.replace(old.sourceSha256, hash)
  if (kept.length === keys.length && JSON.parse(comment.exec(replaced)[2]).sourceSha256 === hash) return replaced
  return writeBlock("kinoko-table", Object.fromEntries(Object.entries(next).map(([key, value]) => [key, kept.includes(key) ? old[key] : value])))
}

function plainTable({ rows }) {
  return { type: "table", content: rows.map(({ isHeader, cells }) => ({
    type: "tableRow", content: cells.map(({ content, align }) => ({ type: isHeader ? "tableHeader" : "tableCell", attrs: { align }, content: content.toJSON() }))
  })) }
}

// 書式と結合を除いた、値と列の配置だけを比べる。
function hasSameValues(a, b) {
  return a.rows.length === b.rows.length && a.rows.every((row, r) => {
    const other = b.rows[r]
    return row.isHeader === other.isHeader && row.cells.length === other.cells.length &&
      row.cells.every((cell, c) => (cell.align ?? null) === (other.cells[c].align ?? null) && cell.content.eq(other.cells[c].content))
  })
}

/** 表と設定をまとめた原文のうち、表の部分。表の中に空行は入らない。 */
export function tablePart(raw) { return /^[\s\S]*?(?=\n[ \t]*(?:\n|$)|$)/.exec(raw)[0] }

/** previousは変更前のブロック。値が変わっていなければ、表の原文をそのまま使う。 */
export function serializeTable(table, serialize, previous) {
  const grid = readGrid(table)
  let text = null
  if (previous?.node.type.name === "table" && hasSameValues(readGrid(previous.node), grid)) text = tablePart(previous.raw)
  if (!grid.id) return text ?? serialize(plainTable(grid))
  // 列の数がそろっていない行があると、書式を適用できない。
  const columns = width(grid)
  if (!text?.split("\n").every(line => countCells(line) === columns)) text = serialize(plainTable(grid))
  return text + "\n\n" + writeSettings(grid, hashTable(text))
}

/** 設定を表に反映する。checkHashがfalseなら、表の内容が変わっていても反映する。 */
export function applyComment(table, text, source, checkHash = true) {
  const match = comment.exec(source)
  const grid = readGrid(table)
  const columns = width(grid)
  const settings = readTable(match[2], columns, grid.rows.length - 1)
  if (checkHash && !text.split("\n").every(line => countCells(line) === columns)) return { reason: "列の数がそろっていない行があります。" }
  if (checkHash && settings.hash !== hashTable(text)) return { reason: "表の内容が、書式を設定した後に変わっています。" }
  const { id, widths, heights, border, header, styles, merges } = settings
  const rows = grid.rows.map((row, r) => ({
    ...row, height: r ? heights[r - 1] ?? null : null,
    cells: row.cells.map((cell, c) => ({ ...cell, style: (r ? styles.get(`${r - 1},${c}`) : header) ?? null }))
  }))
  return { grid: {
    ...grid, id, comment: source, widths, border, rows,
    merges: merges.map(merge => ({ ...merge, top: merge.top + 1, bottom: merge.bottom + 1 }))
  } }
}

function emptyCell({ schema }, align, style) { return { content: Fragment.from(schema.nodes.paragraph.create()), align, style } }

// 合計を100に保ち、どの列も1以上にする。
function fitWidths(widths) {
  if (!widths || widths.length > 100) return null
  const total = widths.reduce((sum, value) => sum + value, 0)
  const result = widths.map(value => Math.max(1, Math.floor(value * 100 / total)))
  for (let rest = 100 - result.reduce((sum, value) => sum + value, 0); rest; rest -= Math.sign(rest)) {
    const gaps = result.map((value, i) => rest < 0 && value === 1 ? -Infinity : (widths[i] * 100 / total - value) * Math.sign(rest))
    result[gaps.indexOf(Math.max(...gaps))] += Math.sign(rest)
  }
  return result
}

const axes = { row: ["top", "bottom"], column: ["left", "right"] }

/** indexの前に、値のない行か列を加える。途中に入る結合は広げる。書式はlikeの行か列に合わせる。 */
export function insert(grid, axis, index, like) {
  const [start, end] = axes[axis]
  const merges = grid.merges.map(merge => ({
    ...merge, [start]: merge[start] + (merge[start] >= index), [end]: merge[end] + (merge[end] >= index)
  }))
  if (axis === "row") {
    const source = grid.rows[like]
    const header = grid.rows[0]
    const row = { isHeader: false, height: source.isHeader ? null : source.height,
      cells: source.cells.map((cell, c) => emptyCell(grid, header.cells[c]?.align ?? null, source.isHeader ? null : cell.style)) }
    return { ...grid, merges, rows: grid.rows.toSpliced(index, 0, row) }
  }
  const rows = grid.rows.map(row => ({ ...row, cells: row.cells.toSpliced(index, 0, emptyCell(grid, null, row.cells[like].style)) }))
  return { ...grid, merges, rows, widths: fitWidths(grid.widths?.toSpliced(index, 0, 100 / grid.widths.length)) }
}

/** firstからlastまでの行か列を除く。一部だけ除く結合は縮め、残った範囲の左上の値を表示する。 */
export function remove(grid, axis, first, last) {
  const [start, end] = axes[axis]
  const count = last - first + 1
  const merges = grid.merges.flatMap(merge => {
    const before = Math.max(0, Math.min(merge[end], first - 1) - merge[start] + 1)
    const after = Math.max(0, merge[end] - Math.max(merge[start], last + 1) + 1)
    if (!before && !after) return []
    const from = before ? merge[start] : Math.max(merge[start] - count, first)
    const next = { ...merge, [start]: from, [end]: from + before + after - 1 }
    return next.top === next.bottom && next.left === next.right ? [] : [next]
  })
  if (axis === "row") return { ...grid, merges, rows: grid.rows.toSpliced(first, count) }
  const rows = grid.rows.map(row => ({ ...row, cells: row.cells.toSpliced(first, count) }))
  return { ...grid, merges, rows, widths: fitWidths(grid.widths?.toSpliced(first, count)) }
}

export function merge(grid, range) { return { ...grid, merges: [...grid.merges.filter(other => !contains(range, other)), range].toSorted((a, b) => a.top - b.top || a.left - b.left) } }
export function split(grid, range) { return { ...grid, merges: grid.merges.filter(merge => !overlaps(merge, range)) } }

/** 範囲の中で表示しているセルに、changesの項目だけを設定する。値がnullの項目は外す。見出しは行全体にそろえる。 */
export function setStyle(grid, range, changes) {
  const change = style => {
    const next = { ...style, ...changes }
    for (const key of Object.keys(next)) if (next[key] === null) delete next[key]
    return next
  }
  const isHidden = (r, c) => grid.merges.some(merge => isInside(merge, r, c) && (merge.top !== r || merge.left !== c))
  return { ...grid, rows: grid.rows.map((row, r) => ({ ...row, cells: row.cells.map((cell, c) =>
    (r === 0 ? range.top === 0 : isInside(range, r, c) && !isHidden(r, c)) ? { ...cell, style: change(cell.style) } : cell) })) }
}

export function clear(grid) {
  return { ...grid, id: null, comment: null, widths: null, border: null, merges: [],
    rows: grid.rows.map(row => ({ ...row, height: null, cells: row.cells.map(cell => ({ ...cell, style: null })) })) }
}

/** 見出しのない表は、書き出すと空の見出しが加わる。番地がずれないよう、先に加える。 */
export function withHeader(grid) {
  if (grid.rows[0].isHeader) return grid
  const row = { isHeader: true, height: null, cells: Array.from({ length: width(grid) }, (_, c) => emptyCell(grid, grid.rows[0].cells[c]?.align ?? null, null)) }
  return { ...grid, rows: [row, ...grid.rows], merges: grid.merges.map(merge => ({ ...merge, top: merge.top + 1, bottom: merge.bottom + 1 })) }
}

const internal = { default: null, rendered: false, parseHTML: () => null }

/** 標準の表の部品に、書式の属性と表示を加える。 */
export function withKinoko(extension) {
  const attributes = added => ({ addAttributes() { return { ...this.parent?.(), ...added } } })
  if (extension.name === "table") return extension.extend({
    ...attributes({ kinoko: internal }),
    // 列幅と罫線は、標準の表示に加える。設定が変わると表示は作り直される。
    addNodeView() {
      const create = this.parent()
      return props => {
        const view = create(props)
        const { widths, border } = props.node.attrs.kinoko ?? {}
        if (border) view.table.style.setProperty("--cell-border", borderCss(border))
        if (widths) view.table.className = "sized"
        widths?.forEach((value, i) => { view.colgroup.children[i].style.width = value + "%" })
        return view
      }
    }
  })
  if (extension.name === "tableRow") return extension.extend(attributes({
    height: { ...internal, rendered: true, renderHTML: ({ height }) => height ? { style: `height:${height}px` } : {} }
  }))
  if (!/^table(?:Cell|Header)$/.test(extension.name)) return extension
  return extension.extend(attributes({
    style: { ...internal, rendered: true, renderHTML: ({ style }) => style ? { style: styleCss(style) } : {} },
    hidden: {
      ...internal, rendered: true,
      // 位置は左上のセルからの数で示す。番地は表の中の場所で変わるため、確認画面で表示する。
      renderHTML: ({ hidden }) => {
        const texts = hidden?.map(item => item.content ? plainText(item.content) : "").filter(Boolean) ?? []
        return texts.length ? { title: "結合で隠れている値\n" + texts.slice(0, 20).map(shorten).join("\n") + (texts.length > 20 ? `\nほか ${texts.length - 20} 件` : "") } : {}
      }
    }
  }))
}

function plainText(nodes) { return nodes.map(node => node.text ?? (node.type === "hardBreak" ? " " : plainText(node.content ?? []))).join("") }
export function shorten(text) { return text.length <= 40 ? text : [...text].slice(0, 39).join("") + "…" }
