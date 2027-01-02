import { parseCells } from "./table-cells.js"

// 表計算ソフトがコピーしたHTMLから、専用の書式で表せるものだけを読み取る。
// 値はタブ区切りの文字から取り、HTMLは文書に入れない。

const names = {
  black: "#000000", white: "#FFFFFF", red: "#FF0000", lime: "#00FF00", green: "#008000", blue: "#0000FF", yellow: "#FFFF00", aqua: "#00FFFF", cyan: "#00FFFF",
  fuchsia: "#FF00FF", magenta: "#FF00FF", gray: "#808080", grey: "#808080", silver: "#C0C0C0", maroon: "#800000", olive: "#808000", navy: "#000080",
  purple: "#800080", teal: "#008080", orange: "#FFA500"
}

export function readColor(text) {
  const value = text?.trim().toLowerCase() ?? ""
  if (names[value]) return names[value]
  if (/^#[0-9a-f]{6}$/.test(value)) return value.toUpperCase()
  if (/^#[0-9a-f]{3}$/.test(value)) return "#" + [...value.slice(1)].map(digit => digit + digit).join("").toUpperCase()
  const parts = /^rgba?\(\s*(\d+)[\s,]+(\d+)[\s,]+(\d+)(?:\s*[,/]\s*([\d.]+%?))?\s*\)$/.exec(value)
  if (!parts || parts[4] && parseFloat(parts[4]) === 0) return null
  return "#" + parts.slice(1, 4).map(part => Math.min(255, Number(part)).toString(16).padStart(2, "0")).join("").toUpperCase()
}

export function readDeclarations(text) {
  const result = {}
  for (const item of text.match(/(?:[^;"']|"[^"]*"|'[^']*')+/g) ?? []) {
    const index = item.indexOf(":")
    if (index > 0) result[item.slice(0, index).trim().toLowerCase()] = item.slice(index + 1).trim()
  }
  return result
}

// Excelは、セルの書式をstyle要素の「.xl65」などに、標準の書式を「td」に書く。
export function readRules(css) {
  const rules = new Map()
  for (const [, selectors, body] of css.replace(/<!--|-->|\/\*[\s\S]*?\*\//g, "").matchAll(/([^{}]+)\{([^{}]*)\}/g))
    for (const selector of selectors.split(",")) {
      const key = selector.trim().toLowerCase()
      if (/^(?:td|\.[\w-]+)$/.test(key)) rules.set(key, { ...rules.get(key), ...readDeclarations(body) })
    }
  return rules
}

function points(size) {
  const match = /^([\d.]+)(pt|px)$/.exec(size ?? "")
  return match ? Number(match[1]) * (match[2] === "px" ? 0.75 : 1) : null
}

/** 標準の書式（base）と違う指定だけを、専用の書式に直す。lostには、引き継げない書式の名前を加える。 */
export function convertStyle(css, base, lost) {
  const style = {}
  const fill = readColor(css["background-color"] ?? css.background?.replace(/\s*(?:none|repeat.*)$/, ""))
  if (fill && fill !== "#FFFFFF") style.fill = fill
  const color = readColor(css.color)
  if (color && color !== "#000000" && color !== readColor(base.color)) style.color = color
  if (/^(?:bold|[6-9]00)$/.test(css["font-weight"])) style.bold = true
  if (/underline/.test(`${css["text-decoration"]} ${css["text-decoration-line"]} ${css["text-underline-style"]}`)) style.underline = true
  const size = points(css["font-size"])
  if (size && size !== (points(base["font-size"]) ?? 11)) style.sizePt = Math.min(96, Math.max(6, Math.round(size)))
  if (/^(?:left|center|right)$/.test(css["text-align"])) style.align = css["text-align"]
  if (/^(?:top|middle|bottom)$/.test(css["vertical-align"]) && css["vertical-align"] !== (base["vertical-align"] ?? "bottom")) style.valign = css["vertical-align"]
  if (css["font-style"] === "italic") lost.add("斜体")
  if (/line-through/.test(css["text-decoration"])) lost.add("取り消し線")
  if (css["mso-pattern"] && !/^(?:auto|none|black none|\S+ none)/.test(css["mso-pattern"])) lost.add("塗りつぶしの模様")
  if (css["mso-rotate"] && css["mso-rotate"] !== "0") lost.add("文字の回転")
  if (Object.entries(css).some(([key, value]) => /^border(?:-(?:top|right|bottom|left))?$/.test(key) && /solid|dashed|dotted|double|hairline/.test(value) && !/^0/.test(value))) lost.add("セルごとの罫線")
  if (base["font-family"] && css["font-family"] !== base["font-family"]) lost.add("書体")
  return style
}

// 1つの段落全体にかかるbやfontは、セルの書式として読む。一部だけにかかるものは引き継げない。
function readInner(cell, css, lost) {
  const text = cell.textContent.trim()
  for (const element of cell.querySelectorAll("b,strong,u,i,em,s,font,span,a,img")) {
    const tag = element.localName
    if (tag === "img") {
      lost.add("画像")
      continue
    }
    if (tag === "a") lost.add("リンク")
    const own = readDeclarations(element.getAttribute("style") ?? "")
    if (tag === "b" || tag === "strong") own["font-weight"] = "bold"
    if (tag === "u") own["text-decoration"] = "underline"
    if (tag === "i" || tag === "em") own["font-style"] = "italic"
    if (tag === "s") own["text-decoration"] = "line-through"
    if (element.getAttribute("color")) own.color = element.getAttribute("color")
    if (tag === "a") delete own.color
    const isWhole = element.textContent.trim() === text
    if (isWhole) Object.assign(css, own)
    else if (tag === "font" && element.className || Object.keys(own).some(key => /^(?:font-weight|font-style|text-decoration|color|font-size|background)/.test(key))) lost.add("セルの中の一部の文字の書式")
  }
}

/**
 * 表計算ソフトの表を読む。タブ区切りの文字と行や列の数が合わない場合や、表がない場合はnull。
 * 戻り値のstyles、heightsは左上からの並び、mergesは左上から数えた範囲。
 */
export function readLooks(html, text) {
  const source = html.slice(Math.max(0, html.search(/<(?:!doctype|html|table|style|meta|google)/i)))
  const page = new DOMParser().parseFromString(source, "text/html")
  const tables = page.querySelectorAll("table")
  if (tables.length !== 1) return null
  const rules = readRules([...page.querySelectorAll("style")].map(style => style.textContent).join("\n"))
  const base = rules.get("td") ?? {}
  const values = parseCells(text)
  const columns = Math.max(...values.map(row => row.length))
  const lost = new Set()
  const rows = [...tables[0].rows].filter(row => !/display\s*:\s*none/i.test(row.getAttribute("style") ?? "") && row.getAttribute("height") !== "0")
  const styles = rows.map(() => [])
  const merges = []
  const heights = rows.map(row => {
    const css = readDeclarations(row.getAttribute("style") ?? "")
    // 自動で決まった行の高さは、表計算ソフトの文字に合わせた値のため使わない。
    if (css["mso-height-source"] !== "userset") return null
    const height = points(css.height) ?? Number(row.getAttribute("height")) * 0.75
    return height > 0 ? Math.round(height / 0.75) : null
  })
  rows.forEach((row, r) => {
    let c = 0
    for (const cell of row.cells) {
      while (styles[r][c] !== undefined) c++
      const css = { ...base }
      if (cell.localName === "th") css["font-weight"] = "bold"
      for (const name of cell.classList) Object.assign(css, rules.get("." + name.toLowerCase()))
      for (const [name, key] of [["bgcolor", "background-color"], ["align", "text-align"], ["valign", "vertical-align"]])
        if (cell.getAttribute(name)) css[key] = cell.getAttribute(name).toLowerCase()
      Object.assign(css, readDeclarations(cell.getAttribute("style") ?? ""))
      readInner(cell, css, lost)
      const style = convertStyle(css, base, lost)
      const bottom = Math.min(rows.length, r + cell.rowSpan) - 1
      const right = c + cell.colSpan - 1
      for (let y = r; y <= bottom; y++) for (let x = c; x <= right; x++) styles[y][x] = y === r && x === c && Object.keys(style).length ? style : null
      if (bottom > r || right > c) merges.push({ top: r, left: c, bottom, right })
      c = right + 1
    }
  })
  if (rows.length !== values.length || !styles.every(row => row.length === columns)) return null
  const sizes = [...tables[0].querySelectorAll("col")].flatMap(col => Array(Math.max(1, col.span)).fill(
    points(readDeclarations(col.getAttribute("style") ?? "").width) ?? Number(col.getAttribute("width"))))
  const total = sizes.reduce((sum, size) => sum + size, 0)
  let widths = null
  if (columns <= 50 && sizes.length === columns && sizes.every(size => size > 0)) {
    widths = sizes.map(size => Math.max(1, Math.floor(size * 100 / total)))
    while (widths.reduce((sum, width) => sum + width, 0) > 100) widths[widths.indexOf(Math.max(...widths))]--
    for (let rest = 100 - widths.reduce((sum, width) => sum + width, 0), i = 0; rest > 0; rest--, i++) widths[i % columns]++
  }
  return { styles, merges, heights, widths, lost }
}

/** 引き継ぐ書式と引き継がない書式を、確認画面に示す文にする。書式がなければnull。 */
export function describeLooks({ styles, merges, heights, widths, lost }, isHeader, fillsTable) {
  const all = styles.flat().filter(Boolean)
  const labels = [["fill", "背景の色"], ["color", "文字の色"], ["bold", "太字"], ["underline", "下線"], ["sizePt", "文字の大きさ"], ["align", "横の位置"], ["valign", "縦の位置"]]
  const kept = labels.filter(([key]) => all.some(style => style[key] !== undefined)).map(([, label]) => label)
  const usable = merges.filter(merge => !isHeader || merge.top > 0)
  if (usable.length) kept.push(`結合${usable.length}か所`)
  if (heights.some((height, r) => height && (r || !isHeader))) kept.push("行の高さ")
  const missing = [...lost]
  if (usable.length < merges.length) missing.push("見出しの行にかかる結合")
  if (isHeader && styles[0].some(style => JSON.stringify(style) !== JSON.stringify(styles[0][0]))) missing.push("見出しのセルごとの書式（先頭のセルにそろえます）")
  if (!kept.length && !missing.length) return null
  if (fillsTable && widths && kept.length) kept.push("列幅")
  return { kept, missing }
}
