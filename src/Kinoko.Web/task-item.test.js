import { test } from "node:test"
import assert from "node:assert/strict"
import { Editor } from "@tiptap/core"
import { StarterKit } from "@tiptap/starter-kit"
import { TaskList } from "@tiptap/extension-list"
import { Markdown } from "@tiptap/markdown"
import { NestedTaskItem } from "./task-item.js"

function open(source) {
  const editor = new Editor({
    element: null,
    content: { type: "doc", content: [{ type: "paragraph" }] },
    extensions: [StarterKit.configure({ trailingNode: false }), TaskList, NestedTaskItem, Markdown]
  })
  editor.commands.setContent(editor.markdown.parse(source), { errorOnInvalidContent: true })
  return editor
}

// 画面と同じ優先順位で、指定した本文の先頭にカーソルを置いてTabを押す。
function pressTab(source, text, shiftKey = false) {
  const editor = open(source)
  editor.state.doc.descendants((node, position) => {
    if (node.text === text) editor.commands.setTextSelection(position)
  })
  const event = { key: "Tab", shiftKey, preventDefault() {}, stopPropagation() {} }
  const view = { state: editor.state, dispatch: transaction => editor.view.dispatch(transaction) }
  editor.extensionManager.plugins.some(plugin => plugin.props.handleKeyDown?.call(plugin, view, event))
  return editor.getMarkdown()
}

test("入れ子を含むチェックリストを開き、同じ原文に戻せる", () => {
  for (const source of [
    "- [ ] 未完了\n- [x] 完了\n  - [ ] 入れ子の項目",
    "- [ ] 親\n  - [x] 子\n    - [ ] 孫\n- [ ] 次",
    "- [ ] 親\n  - 通常\n  - [ ] 子\n  - 通常",
    "- [ ] 親\n  1. 番号\n  2. 番号",
    "- 通常\n  - [ ] 子\n    - 通常"
  ]) assert.equal(open(source).getMarkdown(), source)
})

test("Tabでチェック項目を字下げし、Shift+Tabで戻す", () => {
  const flat = "- [ ] 親\n- [x] 子"
  const nested = "- [ ] 親\n  - [x] 子"
  assert.equal(pressTab(flat, "子"), nested)
  assert.equal(pressTab(nested, "子", true), flat)
})

test("チェックリスト内の通常の箇条書きでは親のチェック項目を動かさない", () => {
  const source = "- [ ] 前\n- [x] 親\n  - 一\n  - 二"
  assert.equal(pressTab(source, "二"), "- [ ] 前\n- [x] 親\n  - 一\n    - 二")
  assert.equal(pressTab(source, "一"), source)
  assert.equal(pressTab(source, "二", true), "- [ ] 前\n- [x] 親\n  - 一\n\n  二")
})
