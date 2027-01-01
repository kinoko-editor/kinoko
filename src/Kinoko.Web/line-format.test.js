import { test } from "node:test"
import assert from "node:assert/strict"
import { Editor } from "@tiptap/core"
import { StarterKit } from "@tiptap/starter-kit"
import { Markdown } from "@tiptap/markdown"
import { isolateLines, startsBlock } from "./line-format.js"

// 「|」の位置にカーソルを置く。2つあれば、その間を選ぶ。
function open(source) {
  const editor = new Editor({
    element: null,
    content: { type: "doc", content: [{ type: "paragraph" }] },
    extensions: [StarterKit.configure({ trailingNode: false }), Markdown]
  })
  editor.commands.setContent(editor.markdown.parse(source), { errorOnInvalidContent: true })
  const found = []
  editor.state.doc.descendants((node, position) => {
    if (node.isText) for (const match of node.text.matchAll(/\|/g)) found.push(position + match.index)
  })
  const { tr } = editor.state
  for (const position of found.toReversed()) tr.delete(position, position + 1)
  editor.view.dispatch(tr)
  editor.commands.setTextSelection({ from: found[0], to: (found[1] ?? found[0] + 1) - 1 })
  return editor
}

const shape = editor => editor.state.doc.content.content.map(node => node.type.name + ":" +
  node.textBetween(0, node.content.size, "/", leaf => leaf.type.name === "hardBreak" ? "⏎" : ""))

test("選んだ行だけを段落から切り離す", () => {
  const cases = [
    ["一  \n二|  \n三", ["paragraph:一", "paragraph:二", "paragraph:三"]],
    ["一|  \n二  \n三", ["paragraph:一", "paragraph:二⏎三"]],
    ["一  \n二  \n三|", ["paragraph:一⏎二", "paragraph:三"]],
    ["一  \n|二  \n三|  \n四", ["paragraph:一", "paragraph:二⏎三", "paragraph:四"]],
    ["一|二", ["paragraph:一二"]]
  ]
  for (const [source, expected] of cases) {
    const editor = open(source)
    isolateLines(editor)
    assert.deepEqual(shape(editor), expected)
  }
  const editor = open("一  \n|二三|  \n四")
  isolateLines(editor)
  const { from, to } = editor.state.selection
  assert.equal(editor.state.doc.textBetween(from, to), "二三")
})

test("改行した行の先頭の記号だけを、書式の始まりとみなす", () => {
  for (const [line, text, expected] of [
    ["#", " ", true], ["-", " ", true], ["--", "-", true], ["1.", " ", true], [">", " ", true],
    ["二 #", " ", false], ["#", "あ", false], ["##", "#", false]
  ]) {
    const editor = open("一|")
    editor.view.dispatch(editor.state.tr.insertText(line))
    assert.equal(startsBlock(editor.state.selection.$from, text), false, line)
    editor.commands.setContent({ type: "doc", content: [{ type: "paragraph", content: [{ type: "text", text: "一" }, { type: "hardBreak" }] }] })
    editor.commands.setTextSelection(3)
    editor.view.dispatch(editor.state.tr.insertText(line))
    assert.equal(startsBlock(editor.state.selection.$from, text), expected, line)
  }
})
