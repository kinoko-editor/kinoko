import { test } from "node:test"
import assert from "node:assert/strict"
import { Editor } from "@tiptap/core"
import { StarterKit } from "@tiptap/starter-kit"
import { TableKit } from "@tiptap/extension-table"
import { Markdown } from "@tiptap/markdown"
import { CellSelection, TableMap } from "@tiptap/pm/tables"
import { cellPlace, cellPosition, copyCells, formatCells, parseCells, pasteCells, textRange } from "./table-cells.js"

const source = "| A | B |\n| --- | ---: |\n| 1 | 2 |\n| 3 | 4 |"

// fromのセルにカーソルを置く。toもあれば、その間のセルを選ぶ。
function open(markdown, from, to) {
  const editor = new Editor({
    element: null,
    content: { type: "doc", content: [{ type: "paragraph" }] },
    extensions: [StarterKit.configure({ trailingNode: false }), TableKit, Markdown]
  })
  editor.commands.setContent(editor.markdown.parse(markdown), { errorOnInvalidContent: true })
  const table = editor.state.doc.firstChild
  const at = ([row, column]) => 1 + TableMap.get(table).positionAt(row, column, table)
  if (to) editor.view.dispatch(editor.state.tr.setSelection(CellSelection.create(editor.state.doc, at(from), at(to))))
  else if (from) editor.commands.setTextSelection(at(from) + 2)
  return editor
}

function paste(editor, text) {
  editor.view.dispatch(pasteCells(editor.state, text).transaction)
  return editor.getMarkdown().trim().split("\n").map(line => line.replace(/ +/g, " ").replace(/-+/g, "-"))
}

test("Excelがコピーした文字を行と列に分ける", () => {
  for (const [text, expected] of [
    ["a\tb\r\nc\td\r\n", [["a", "b"], ["c", "d"]]],
    ["a\r\n", [["a"]]],
    ["", [[""]]],
    ["a\t\r\n\tb\r\n", [["a", ""], ["", "b"]]],
    ["a\r\n\r\nb\r\n", [["a"], [""], ["b"]]],
    ["\"一行目\n二行目\"\tb\r\n", [["一行目\n二行目", "b"]]],
    ["\"\"\"引用\"\"\n次\"\r\n", [["\"引用\"\n次"]]],
    ["\"引用\"\tb", [["\"引用\"", "b"]]],
    ["\"閉じない\tb\nc", [["\"閉じない", "b"], ["c"]]],
    ["5\" x 3\"\tb", [["5\" x 3\"", "b"]]]
  ]) assert.deepEqual(parseCells(text), expected, JSON.stringify(text))
})

test("コピーした値は、貼り付けると同じ行と列に戻る", () => {
  const rows = [["a", "", "一行目\n二行目"], ["\"引用\"", "\"\"", "5\" 管"], ["タブ\tあり", "a|b", ""]]
  assert.deepEqual(parseCells(formatCells(rows)), rows)
  assert.equal(formatCells([["a", "b"], ["c", "d"]]), "a\tb\r\nc\td")
})

test("選んだセルだけを、行と列を保ってコピーする", () => {
  assert.equal(copyCells(open(source, [0, 0], [1, 1]).state), "A\tB\r\n1\t2")
  assert.equal(copyCells(open(source, [2, 1], [1, 1]).state), "2\r\n4")
  const formatted = "| A |\n| --- |\n| **太字**と`x` |\n| |"
  assert.equal(copyCells(open(formatted, [1, 0], [2, 0]).state), "太字とx\r\n")
  // <br>の解析には画面が必要なため、改行は貼り付けて作る。
  const editor = open(source, [1, 0])
  paste(editor, "\"一\n二\"\t値")
  editor.view.dispatch(editor.state.tr.setSelection(CellSelection.colSelection(editor.state.doc.resolve(1 + TableMap.get(editor.state.doc.firstChild).positionAt(1, 0, editor.state.doc.firstChild)))))
  assert.equal(copyCells(editor.state), "A\r\n\"一\n二\"\r\n3")
})

test("カーソルのあるセルから、行と列に分けて貼り付ける", () => {
  assert.deepEqual(paste(open(source, [1, 0]), "x\ty\r\nz\tw\r\n"), ["| A | B |", "| - | -: |", "| x | y |", "| z | w |"])
  assert.deepEqual(paste(open(source, [0, 1]), "x\r\ny\r\n"), ["| A | x |", "| - | -: |", "| 1 | y |", "| 3 | 4 |"])
})

test("足りない行と列を増やし、列の配置を引き継ぐ", () => {
  const editor = open(source, [2, 1])
  assert.deepEqual(paste(editor, "x\ty\r\nz\tw\r\n"),
    ["| A | B | |", "| - | -: | - |", "| 1 | 2 | |", "| 3 | x | y |", "| | z | w |"])
  const table = editor.state.doc.firstChild
  assert.deepEqual(table.content.content.map(row => row.lastChild.type.name),
    ["tableHeader", "tableCell", "tableCell", "tableCell"])
  assert.equal(table.child(3).child(1).attrs.align, "right")
})

test("列の数がそろわない内容では、値のないセルを変えない", () => {
  assert.deepEqual(paste(open(source, [1, 0]), "x\r\ny\tz\r\n").slice(2), ["| x | 2 |", "| y | z |"])
})

test("選んだ範囲が整数倍なら繰り返し、そうでなければ左上から貼り付ける", () => {
  assert.deepEqual(paste(open(source, [1, 0], [2, 1]), "x").slice(2), ["| x | x |", "| x | x |"])
  assert.deepEqual(paste(open(source, [2, 1], [1, 0]), "x\ty").slice(2), ["| x | y |", "| x | y |"])
  assert.deepEqual(paste(open(source, [0, 0], [1, 1]), "x\r\ny\r\nz"), ["| x | B |", "| - | -: |", "| y | 2 |", "| z | 4 |"])
})

test("1つの値はカーソルの位置に入れ、セルの中の改行も保つ", () => {
  assert.equal(paste(open(source, [1, 0]), "x\r\n")[2], "| x1 | 2 |")
  const editor = open(source, [1, 0])
  assert.equal(paste(editor, "\"x\ny\"\r\n")[2], "| x<br>y1 | 2 |")
  assert.equal(editor.state.selection.$from.parent.textBetween(0, editor.state.selection.$from.parentOffset, "", "/"), "x/y")
})

test("貼り付けた値は記号も文字のまま残り、開き直しても変わらない", () => {
  const values = [["a|b", "*x*", "<b>"], ["C:\\dir\\", "- [ ] #", "[x](y)"], ["`q`", "&amp;", "~~x~~"]]
  const editor = open("| A | B | C |\n| --- | --- | --- |\n| | | |", [1, 0])
  paste(editor, formatCells(values))
  const reopened = open(editor.getMarkdown(), [1, 0], [3, 2])
  assert.deepEqual(parseCells(copyCells(reopened.state)), values)
})

test("表の外では扱わず、大きすぎる表は作らない", () => {
  assert.equal(pasteCells(open("本文").state, "a\tb"), null)
  const { state } = open(source, [1, 0])
  assert.deepEqual(pasteCells(state, "x\n".repeat(20000)), { tooLarge: true })
  assert.ok(pasteCells(state, "x\n".repeat(4000)).transaction)
})

test("貼り付けた後と複数のセルを選んだ後は、そのセルの先頭を位置とする", () => {
  const editor = open(source, [1, 0], [2, 1])
  const { from } = textRange(editor.state.selection)
  assert.equal(editor.state.doc.resolve(from).parent.textContent, "1")
  paste(editor, "x\ty\r\nz\tw")
  assert.deepEqual(textRange(editor.state.selection), { from, to: from })
})

test("貼り付けで列が増減しても、同じ行と列にカーソルを戻す", () => {
  const before = open(source, [2, 1])
  const after = open(source, [2, 1])
  paste(after, "x\ty\r\nz\tw")
  assert.notEqual(after.state.selection.from, before.state.selection.from)
  assert.equal(cellPosition(before.state.doc, cellPlace(after.state)), before.state.selection.from)
  const removed = open("| A |\n| --- |\n| 1 |").state.doc
  assert.equal(removed.resolve(cellPosition(removed, cellPlace(after.state))).parent.textContent, "1")
  assert.equal(cellPlace(open("本文").state), null)
})
