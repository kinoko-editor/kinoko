import { test } from "node:test"
import assert from "node:assert/strict"
import { convertStyle, describeLooks, readColor, readDeclarations, readRules } from "./kinoko-paste.js"

test("表計算ソフトの色を読む", () => {
  for (const [text, expected] of [
    ["red", "#FF0000"], ["#1f4e9e", "#1F4E9E"], ["#abc", "#AABBCC"], ["rgb(1, 2, 255)", "#0102FF"], ["rgba(1,2,3,0)", null],
    ["windowtext", null], ["transparent", null], ["url(x)", null], [undefined, null]
  ]) assert.equal(readColor(text), expected, text)
})

test("Excelのstyle要素から、セルの種類ごとの書式を読む", () => {
  const rules = readRules(`<!--table {mso-displayed-decimal-separator:"\\.";}
    td {color:black; font-size:11.0pt; font-weight:400; vertical-align:middle; font-family:游ゴシック;}
    .xl65 {background:#FFF2CC; mso-pattern:black none; font-weight:700; mso-number-format:"yyyy;@";} -->`)
  assert.equal(rules.get(".xl65")["mso-number-format"], "\"yyyy;@\"")
  const lost = new Set()
  assert.deepEqual(convertStyle({ ...rules.get("td"), ...rules.get(".xl65") }, rules.get("td"), lost), { fill: "#FFF2CC", bold: true })
  assert.deepEqual([...lost], [])
})

test("引き継げない書式を数え、許可していない値は渡さない", () => {
  const lost = new Set()
  const css = readDeclarations("background:url(https://example.com/a.png);color:red;font-style:italic;text-decoration:line-through;border:.5pt solid black;font-size:200pt;position:fixed")
  assert.deepEqual(convertStyle(css, {}, lost), { color: "#FF0000", sizePt: 96 })
  assert.deepEqual([...lost], ["斜体", "取り消し線", "セルごとの罫線"])
})

test("確認画面に示す内容をまとめる", () => {
  const looks = { styles: [[{ bold: true }, null], [null, { fill: "#FFFF00" }]], merges: [{ top: 0, left: 0, bottom: 0, right: 1 }], heights: [null, 30], widths: [40, 60], lost: new Set(["斜体"]) }
  assert.deepEqual(describeLooks(looks, false, true), { kept: ["背景の色", "太字", "結合1か所", "行の高さ", "列幅"], missing: ["斜体"] })
  assert.deepEqual(describeLooks(looks, true, false).missing, ["斜体", "見出しの行にかかる結合", "見出しのセルごとの書式（先頭のセルにそろえます）"])
  assert.equal(describeLooks({ styles: [[null]], merges: [], heights: [null], widths: [100], lost: new Set() }, false, true), null)
})
