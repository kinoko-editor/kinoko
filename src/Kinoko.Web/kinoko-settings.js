// 専用の書式の検査と書き出し。判定と文言は、閲覧で使うKinokoSettings.csと同じにする。
// 行と列は0から数え、見出しの行を含めない。

const unreadable = "設定をJSONとして読み取れません。キーの重複や末尾のカンマも使えません。"
const styleKeys = ["fill", "color", "bold", "underline", "sizePt", "align", "valign"]
const lineStyles = ["solid", "dashed", "dotted", "none"]
export const defaultBorder = { style: "solid", widthPx: 1, color: "#809997" }

export class SettingError extends Error {}

function fail(message) { throw new SettingError(message) }
function has(value, key) { return Object.hasOwn(value, key) }
function isObject(value) { return typeof value === "object" && value !== null && !Array.isArray(value) }
function isInteger(value, minimum, maximum) { return Number.isInteger(value) && value >= minimum && value <= maximum }
export function isColor(value) { return typeof value === "string" && /^#[0-9A-Fa-f]{6}$/.test(value) }

function countKeys(value) {
  if (typeof value !== "object" || value === null) return 0
  const own = Array.isArray(value) ? 0 : Object.keys(value).length
  return Object.values(value).reduce((sum, item) => sum + countKeys(item), own)
}

function parse(json, keys) {
  if (json.includes("--")) fail("コメントの中に「--」があります。")
  let value
  try {
    value = JSON.parse(json)
  } catch {
    fail(unreadable)
  }
  // JSON.parseは重複したキーの最後だけを残すため、原文にあるキーの数と比べる。
  const written = [...json.matchAll(/"(?:[^"\\]|\\.)*"(\s*:)?/g)].filter(match => match[1]).length
  if (!isObject(value) || written !== countKeys(value)) fail(unreadable)
  if (!has(value, "v") || value.v !== 1) fail("対応していない版（v）の設定です。")
  const unknown = Object.keys(value).find(key => !keys.includes(key))
  if (unknown !== undefined) fail(`対応していない設定「${unknown}」があります。`)
  return value
}

export function cellName(row, column) {
  let name = ""
  for (let rest = column + 1; rest > 0; rest = Math.floor((rest - 1) / 26)) name = String.fromCharCode(65 + (rest - 1) % 26) + name
  return name + (row + 1)
}

export function rangeName({ top, left, bottom, right }) {
  const first = cellName(top, left)
  return top === bottom && left === right ? first : `${first}:${cellName(bottom, right)}`
}

function parseCell(text) {
  const match = /^([A-Z]{1,3})([1-9][0-9]{0,6})$/.exec(text)
  if (!match) return null
  const column = [...match[1]].reduce((sum, letter) => sum * 26 + letter.charCodeAt(0) - 64, 0)
  return [Number(match[2]) - 1, column - 1]
}

function readRange(text, columns, rows) {
  const cells = text.split(":").map(parseCell)
  const [[top, left], [bottom, right]] = cells.length <= 2 && cells.every(Boolean) ? [cells[0], cells.at(-1)] : [[1, 0], [0, 0]]
  if (bottom < top || right < left) fail(`セルの範囲「${text}」が正しくありません。`)
  if (bottom >= rows || right >= columns) fail(`セルの範囲「${text}」が表の外にあります。`)
  return { top, left, bottom, right }
}

function readStyle(value, isCell) {
  if (!isObject(value)) fail("書式の指定が正しくありません。")
  const style = {}
  for (const [name, item] of Object.entries(value)) {
    if (!isCell && name === "v") continue
    if (!styleKeys.includes(name)) fail(`対応していない設定「${name}」があります。`)
    const valid = name === "fill" || name === "color" ? isColor(item)
      : name === "bold" || name === "underline" ? typeof item === "boolean"
      : name === "sizePt" ? isInteger(item, 6, 96)
      : isCell && (name === "align" ? ["left", "center", "right"] : ["top", "middle", "bottom"]).includes(item)
    if (!valid) fail(`書式「${name}」の値が正しくありません。`)
    style[name] = item
  }
  return style
}

function readWidths(value, columns) {
  const valid = Array.isArray(value) && value.length === columns && value.every(item => isInteger(item, 1, 100)) &&
    value.reduce((sum, item) => sum + item, 0) === 100
  if (!valid) fail("列幅（widthPct）は、列と同じ数の正の整数で、合計を100にしてください。")
  return value
}

function readHeights(value, rows) {
  const problem = "行の高さ（minHeightPx）が正しくありません。"
  if (!isObject(value)) fail(problem)
  return Object.fromEntries(Object.entries(value).map(([name, height]) => {
    const cell = parseCell("A" + name)
    if (!cell || cell[0] >= rows || !isInteger(height, 1, 10000)) fail(problem)
    return [cell[0], height]
  }))
}

function readBorder(value) {
  const valid = isObject(value) && Object.entries(value).every(([name, item]) =>
    name === "style" ? lineStyles.includes(item) : name === "widthPx" ? isInteger(item, 1, 8) : name === "color" && isColor(item))
  if (!valid) fail("罫線（border）が正しくありません。")
  return value
}

function readStyles(value, columns, rows) {
  if (!isObject(value)) fail("書式の指定が正しくありません。")
  const styles = new Map()
  for (const [name, item] of Object.entries(value)) {
    const range = readRange(name, columns, rows)
    const style = readStyle(item, true)
    for (let row = range.top; row <= range.bottom; row++) {
      for (let column = range.left; column <= range.right; column++) {
        const key = `${row},${column}`
        const old = styles.get(key) ?? {}
        const repeated = styleKeys.find(key => has(old, key) && has(style, key))
        if (repeated) fail(`セル「${cellName(row, column)}」に、書式「${repeated}」が重複しています。`)
        styles.set(key, { ...old, ...style })
      }
    }
  }
  return styles
}

function readMerges(value, columns, rows) {
  if (!Array.isArray(value)) fail("結合（merge）が正しくありません。")
  const used = new Set()
  return value.map(text => {
    if (typeof text !== "string") fail("結合（merge）が正しくありません。")
    const range = readRange(text, columns, rows)
    if (range.top === range.bottom && range.left === range.right) fail(`結合の範囲「${text}」は、2つ以上のセルにしてください。`)
    for (let row = range.top; row <= range.bottom; row++) {
      for (let column = range.left; column <= range.right; column++) {
        const key = `${row},${column}`
        if (used.has(key)) fail(`結合の範囲「${text}」が、ほかの結合と重なっています。`)
        used.add(key)
      }
    }
    return range
  })
}

/** rowsは見出しを除く行の数。列の数と行の数が合わない指定は受け付けない。 */
export function readTable(json, columns, rows) {
  const value = parse(json, ["v", "id", "sourceSha256", "widthPct", "minHeightPx", "border", "header", "styles", "merge"])
  if (typeof value.id !== "string" || !/^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$/.test(value.id)) fail("表の名前（id）が正しくありません。")
  if (typeof value.sourceSha256 !== "string" || !/^[0-9a-f]{64}$/.test(value.sourceSha256)) fail("照合値（sourceSha256）が正しくありません。")
  return {
    id: value.id,
    hash: value.sourceSha256,
    widths: has(value, "widthPct") ? readWidths(value.widthPct, columns) : null,
    heights: has(value, "minHeightPx") ? readHeights(value.minHeightPx, rows) : {},
    border: has(value, "border") ? readBorder(value.border) : null,
    header: has(value, "header") ? readStyle(value.header, true) : {},
    styles: has(value, "styles") ? readStyles(value.styles, columns, rows) : new Map(),
    merges: has(value, "merge") ? readMerges(value.merge, columns, rows) : []
  }
}

export function readText(json) {
  const style = readStyle(parse(json, ["v", "color", "fill", "sizePt", "underline", "bold"]), false)
  return Object.keys(style).length ? style : fail("文字の書式が指定されていません。")
}

export function paperSize(paper, orientation) {
  const size = paper === "A3" ? [297, 420] : [210, 297]
  return orientation === "landscape" ? size.reverse() : size
}

export function readPage(json) {
  const value = parse(json, ["v", "page"])
  if (!has(value, "page")) return null
  const problem = "ページ設定（page）が正しくありません。"
  if (!isObject(value.page) || Object.keys(value.page).some(key => !["paper", "orientation", "marginMm"].includes(key))) fail(problem)
  const page = { paper: "A4", orientation: "portrait", marginMm: [16, 16, 16, 16], ...value.page }
  const { paper, orientation, marginMm: margin } = page
  if (!["A4", "A3"].includes(paper) || !["portrait", "landscape"].includes(orientation) ||
      !Array.isArray(margin) || margin.length !== 4 || !margin.every(side => isInteger(side, 0, 1000))) fail(problem)
  const [width, height] = paperSize(paper, orientation)
  if (margin[0] + margin[2] >= height || margin[1] + margin[3] >= width) fail(problem)
  return page
}

// 背景色だけを指定したセルは、配色にかかわらず読める文字色を補う。
function inkFor(fill) {
  const [red, green, blue] = [1, 3, 5].map(index => {
    const value = parseInt(fill.slice(index, index + 2), 16) / 255
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4
  })
  return 0.2126 * red + 0.7152 * green + 0.0722 * blue > 0.2325 ? "#172f36" : "#ffffff"
}

export function styleCss(style) {
  if (!style) return ""
  const { fill, color, bold, underline, sizePt, align, valign } = style
  const parts = []
  if (fill) parts.push("background:" + fill)
  if (color ?? fill) parts.push("color:" + (color ?? inkFor(fill)))
  if (bold !== undefined) parts.push("font-weight:" + (bold ? "bold" : "normal"))
  if (underline !== undefined) parts.push("text-decoration:" + (underline ? "underline" : "none"))
  if (sizePt) parts.push(`font-size:${sizePt}pt`)
  if (align) parts.push("text-align:" + align)
  if (valign) parts.push("vertical-align:" + valign)
  return parts.join(";")
}

export function borderCss(border) {
  if (!border) return ""
  const { style = "solid", widthPx = 1, color = "#80999788" } = border
  return style === "none" ? "none" : `${widthPx}px ${style} ${color}`
}

/** 文書と表の設定は、差分を読みやすくするため最上位のキーごとに改行する。 */
export function writeBlock(kind, value) {
  const lines = Object.entries(value).map(([key, item]) => `  ${JSON.stringify(key)}: ${JSON.stringify(item)}`)
  return `<!-- ${kind}\n{\n${lines.join(",\n")}\n}\n-->`
}

export function writeText(style) {
  return `<!-- kinoko-text ${JSON.stringify({ v: 1, ...style })} -->`
}

// WebCryptoは結果を待つ必要があり、入力のたびに原文を組み立てる処理では使えない。
const constants = (() => {
  const primes = []
  for (let n = 2; primes.length < 64; n++) if (primes.every(prime => n % prime)) primes.push(n)
  const fraction = value => (value - Math.floor(value)) * 2 ** 32 | 0
  return { start: primes.slice(0, 8).map(prime => fraction(Math.sqrt(prime))), rounds: primes.map(prime => fraction(Math.cbrt(prime))) }
})()

/** 表の見出しの行頭から最後の行末までの照合値。改行の違いは区別しない。 */
export function hashTable(table) {
  const bytes = new TextEncoder().encode(table.replace(/\r\n?/g, "\n"))
  const data = new DataView(new ArrayBuffer(Math.ceil((bytes.length + 9) / 64) * 64))
  new Uint8Array(data.buffer).set(bytes)
  data.setUint8(bytes.length, 0x80)
  data.setBigUint64(data.byteLength - 8, BigInt(bytes.length) * 8n)
  const state = Int32Array.from(constants.start)
  const words = new Int32Array(64)
  const rotate = (value, count) => value >>> count | value << 32 - count
  for (let offset = 0; offset < data.byteLength; offset += 64) {
    for (let i = 0; i < 16; i++) words[i] = data.getInt32(offset + i * 4)
    for (let i = 16; i < 64; i++) {
      const [x, y] = [words[i - 15], words[i - 2]]
      words[i] = words[i - 16] + words[i - 7] + (rotate(x, 7) ^ rotate(x, 18) ^ x >>> 3) + (rotate(y, 17) ^ rotate(y, 19) ^ y >>> 10)
    }
    let [a, b, c, d, e, f, g, h] = state
    for (let i = 0; i < 64; i++) {
      const first = h + (rotate(e, 6) ^ rotate(e, 11) ^ rotate(e, 25)) + (e & f ^ ~e & g) + constants.rounds[i] + words[i] | 0
      const second = (rotate(a, 2) ^ rotate(a, 13) ^ rotate(a, 22)) + (a & b ^ a & c ^ b & c) | 0
      ;[h, g, f, e, d, c, b, a] = [g, f, e, d + first | 0, c, b, a, first + second | 0]
    }
    ;[a, b, c, d, e, f, g, h].forEach((value, i) => { state[i] += value })
  }
  return Array.from(state, value => (value >>> 0).toString(16).padStart(8, "0")).join("")
}

/** 1行にあるセルの数。エスケープした「|」は区切りとして数えない。 */
export function countCells(line) {
  const text = line.trim()
  let count = 1
  for (let i = 0; i < text.length; i++) {
    if (text[i] === "\\") i++
    else if (text[i] === "|" && i > 0 && i < text.length - 1) count++
  }
  return count
}
