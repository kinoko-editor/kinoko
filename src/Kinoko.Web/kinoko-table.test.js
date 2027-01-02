import { test } from "node:test"
import assert from "node:assert/strict"
import { readFileSync } from "node:fs"
import { Editor } from "@tiptap/core"
import { StarterKit } from "@tiptap/starter-kit"
import { TableKit } from "@tiptap/extension-table"
import { Markdown } from "@tiptap/markdown"
import { TableMap } from "@tiptap/pm/tables"
import { hashTable, writeBlock } from "./kinoko-settings.js"
import {
  applyComment, buildTable, clear, hiddenValues, insert, merge, readGrid, remove, serializeTable, setStyle, settle, split, tablePart, withHeader, withKinoko
} from "./kinoko-table.js"
import { copyCells, pasteCells } from "./table-cells.js"
import { CellSelection } from "@tiptap/pm/tables"

const sample = readFileSync(new URL("../../tests/Kinoko.Markdown.Tests/Samples/sample.knmd", import.meta.url), "utf8").match(/^\|[\s\S]*?-->/m)[0]
const plain = "| a | b | c |\n| --- | :---: | --- |\n| 1 | 2 | 3 |\n| 4 | 5 | 6 |\n| 7 | 8 | 9 |"

const editor = new Editor({
  element: null,
  content: { type: "doc", content: [{ type: "paragraph" }] },
  extensions: [StarterKit.configure({ trailingNode: false }), TableKit.extend({ addExtensions() { return this.parent().map(withKinoko) } }), Markdown]
})
const serialize = json => editor.markdown.serialize(json).trim()

function open(raw) {
  const text = tablePart(raw)
  const table = editor.schema.nodeFromJSON(editor.markdown.parse(text).content[0])
  if (text === raw) return { node: table, raw }
  const applied = applyComment(table, text, raw.slice(text.length).trim())
  assert.equal(applied.reason, undefined)
  return { node: buildTable(applied.grid), raw }
}

function change(block, edit) {
  const node = buildTable(settle(edit(readGrid(block.node)), () => "table-1"))
  node.check()
  return { node, raw: serializeTable(node, serialize, block) }
}

const settings = ({ raw }) => JSON.parse(raw.match(/kinoko-table\n([\s\S]*?)-->/)[1])
const lines = ({ raw }) => tablePart(raw).split("\n").map(line => line.replace(/ +/g, " "))

test("書式のある表を読み込み、変えなければ同じ原文を返す", () => {
  const block = open(sample)
  assert.equal(serializeTable(block.node, serialize, block), sample)
  assert.deepEqual(readGrid(block.node).merges, [{ top: 1, left: 0, bottom: 2, right: 0 }, { top: 3, left: 0, bottom: 4, right: 0 }])
  assert.deepEqual(hiddenValues(readGrid(block.node), { top: 1, left: 0, bottom: 2, right: 0 }), [{ name: "A2", text: "基本情報" }])
  assert.equal(TableMap.get(block.node).width, 4)
  // 直前のブロックがなくても、書き出した内容を読み直せる。
  const raw = serializeTable(block.node, serialize)
  assert.ok(open(raw).node.eq(buildTable({ ...readGrid(block.node), comment: raw.slice(tablePart(raw).length).trim() })))
})

test("値を変えても、表と照合値の行だけが変わる", () => {
  const block = open(sample)
  const next = change(block, grid => {
    grid.rows[2].cells[3] = { ...grid.rows[2].cells[3], content: readGrid(open("| 50文字以内 |\n| --- |").node).rows[0].cells[0].content }
    return grid
  })
  assert.equal(next.raw.slice(tablePart(next.raw).length).replace(/[0-9a-f]{64}/, ""), sample.slice(tablePart(sample).length).replace(/[0-9a-f]{64}/, ""))
  assert.equal(settings(next).sourceSha256, hashTable(tablePart(next.raw)))
})

test("結合を解除すると、隠れていた値と書式が戻り、表の原文は変わらない", () => {
  const block = open(sample)
  const next = change(block, grid => split(grid, { top: 3, left: 0, bottom: 4, right: 0 }))
  const [before, after] = [sample, next.raw].map(text => text.split("\n"))
  assert.equal(before.length, after.length)
  assert.deepEqual(after.filter((line, i) => line !== before[i]), ["  \"merge\": [\"A1:A2\"]"])
  const all = change(next, grid => split(grid, { top: 0, left: 0, bottom: 4, right: 3 }))
  assert.equal(tablePart(all.raw), tablePart(sample))
  assert.equal(all.node.child(4).firstChild.attrs.style.fill, "#E6F3EF")
})

test("書式のない表に結合を加え、すべて外すと元に戻る", () => {
  const block = open(plain)
  const merged = change(block, grid => merge(grid, { top: 1, left: 0, bottom: 2, right: 1 }))
  assert.equal(tablePart(merged.raw), plain)
  assert.deepEqual(settings(merged), { v: 1, id: "table-1", sourceSha256: hashTable(plain), merge: ["A1:B2"] })
  assert.ok(open(merged.raw).node.eq(buildTable({ ...readGrid(merged.node), comment: merged.raw.slice(plain.length + 2) })))
  assert.equal(change(merged, grid => split(grid, { top: 1, left: 0, bottom: 1, right: 0 })).raw, plain)
  assert.equal(change(open(sample), clear).raw, tablePart(sample))
})

test("大きい結合は、含まれる結合をまとめる", () => {
  const grid = merge(merge(readGrid(open(plain).node), { top: 1, left: 0, bottom: 2, right: 0 }), { top: 1, left: 0, bottom: 3, right: 1 })
  assert.deepEqual(grid.merges, [{ top: 1, left: 0, bottom: 3, right: 1 }])
  assert.deepEqual(hiddenValues(grid, grid.merges[0]).map(item => item.text), ["2", "4", "5", "7", "8"])
})

test("行と列を増減すると、番地、列幅、行の高さが追従する", () => {
  const block = open(sample)
  const row = settings(change(block, grid => insert(grid, "row", 3, 2)))
  assert.deepEqual(row.merge, ["A1:A2", "A4:A5"])
  assert.deepEqual(row.minHeightPx, { 1: 36, 2: 36, 3: 36 })
  const inside = change(block, grid => insert(grid, "row", 2, 1))
  assert.deepEqual(settings(inside).merge, ["A1:A3", "A4:A5"])
  const column = settings(change(block, grid => insert(grid, "column", 1, 0)))
  assert.equal(column.widthPct.length, 5)
  assert.equal(column.widthPct.reduce((a, b) => a + b), 100)
  assert.deepEqual(Object.keys(column.styles), ["A1:B4", "D1:D3"])
  const removed = change(block, grid => remove(grid, "row", 1, 1))
  assert.deepEqual([settings(removed).merge, settings(removed).minHeightPx], [["A2:A3"], { 1: 36 }])
  assert.match(lines(removed)[2], /^\| 基本情報 \| 氏名/)
  const narrow = settings(change(block, grid => remove(grid, "column", 0, 0)))
  assert.deepEqual([narrow.merge, narrow.widthPct.length, Object.keys(narrow.styles)], [undefined, 3, ["B1:B3"]])
  for (const [first, last, expected] of [[1, 1, ["A1:A2"]], [2, 2, ["A1:A2"]], [1, 2, undefined], [3, 3, ["A1:A2"]], [2, 3, undefined]])
    assert.deepEqual(settings(change(change(open(plain), grid => setStyle(merge(grid, { top: 1, left: 0, bottom: 3, right: 0 }), { top: 1, left: 2, bottom: 3, right: 2 }, { bold: true })),
      grid => remove(grid, "row", first, last))).merge, expected, `${first}-${last}`)
})

test("書式は表示中のセルだけに付け、見出しは行全体にそろえる", () => {
  let block = change(open(plain), grid => merge(grid, { top: 1, left: 0, bottom: 2, right: 0 }))
  block = change(block, grid => setStyle(grid, { top: 1, left: 0, bottom: 2, right: 1 }, { fill: "#FFFF00" }))
  assert.deepEqual(settings(block).styles, { "A1:B1": { fill: "#FFFF00" }, B2: { fill: "#FFFF00" } })
  block = change(block, grid => setStyle(grid, { top: 0, left: 1, bottom: 0, right: 1 }, { bold: false }))
  assert.deepEqual(settings(block).header, { bold: false })
  block = change(block, grid => setStyle(grid, { top: 0, left: 0, bottom: 3, right: 2 }, { fill: null, bold: null }))
  assert.equal(settings(block).styles, undefined)
  assert.equal(settings(block).header, undefined)
})

test("列の数がそろわない表は、書式を付けるときにそろえる", () => {
  const block = change(open("| a | b |\n| --- | --- |\n| 1 |"), grid => setStyle(grid, { top: 1, left: 0, bottom: 1, right: 0 }, { bold: true }))
  assert.equal(lines(block)[2], "| 1 | |")
  open(block.raw)
})

test("見出しのない表は、空の見出しを加えてから番地を決める", () => {
  const { node } = open(plain)
  const grid = withHeader({ ...readGrid(node), rows: readGrid(node).rows.slice(1) })
  assert.equal(grid.rows.length, 4)
  assert.ok(grid.rows[0].isHeader)
})

test("合わない設定は理由を返す", () => {
  const { node } = open(plain)
  const comment = hash => writeBlock("kinoko-table", { v: 1, id: "a", sourceSha256: hash, merge: ["A1:A2"] })
  assert.match(applyComment(node, plain, comment("0".repeat(64))).reason, /変わっています/)
  assert.ok(applyComment(node, plain, comment("0".repeat(64)), false).grid)
  assert.throws(() => applyComment(node, plain, comment(hashTable(plain)).replace("A1:A2", "A1:A9")), /表の外/)
})

function select(node, from, to) {
  editor.commands.setContent({ type: "doc", content: [node.toJSON()] }, { errorOnInvalidContent: true })
  const { doc, tr } = editor.state
  const at = ([row, column]) => 1 + TableMap.get(doc.firstChild).positionAt(row, column, doc.firstChild)
  if (to) editor.view.dispatch(tr.setSelection(CellSelection.create(doc, at(from), at(to))))
  else editor.commands.setTextSelection(at(from) + 2)
  return editor.state
}

test("結合した表のコピーと貼り付け", () => {
  const { node } = change(open(plain), grid => merge(grid, { top: 1, left: 0, bottom: 2, right: 0 }))
  assert.equal(copyCells(select(node, [1, 0], [2, 1])), "1\t2\r\n\t5")
  assert.ok(pasteCells(select(node, [1, 0]), "x\ty").merged)
  assert.ok(pasteCells(select(node, [1, 0], [2, 1]), "x\ty\nz\tw").merged)
  editor.view.dispatch(pasteCells(select(node, [1, 0], [2, 0]), "x").transaction)
  const grid = readGrid(editor.state.doc.firstChild)
  assert.deepEqual([grid.rows[1].cells[0], grid.rows[2].cells[0]].map(cell => cell.content.textBetween(0, cell.content.size)), ["x", "4"])
  editor.view.dispatch(pasteCells(select(node, [3, 2]), "p\tq\nr\ts").transaction)
  const grown = readGrid(editor.state.doc.firstChild)
  assert.deepEqual([grown.rows.length, grown.rows[0].cells.length, grown.merges.length], [5, 4, 1])
})

test("表計算ソフトの書式と結合を、値と一度に貼り付ける", () => {
  const looks = { styles: [[{ bold: true }, { fill: "#00FF00" }], [null, { fill: "#00FF00" }]], merges: [{ top: 0, left: 1, bottom: 1, right: 1 }], heights: [40], widths: [50, 50] }
  editor.view.dispatch(pasteCells(select(open(plain).node, [1, 1]), "x\ty\nz\t", looks, () => "table-7").transaction)
  const block = { node: editor.state.doc.firstChild }
  const value = settings({ raw: serializeTable(block.node, serialize) })
  assert.deepEqual([value.id, value.merge, value.minHeightPx, value.widthPct], ["table-7", ["C1:C2"], { 1: 40 }, undefined])
  assert.deepEqual(value.styles, { B1: { bold: true }, "C1:C2": { fill: "#00FF00" } })
})
