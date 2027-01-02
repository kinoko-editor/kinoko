import { test } from "node:test"
import assert from "node:assert/strict"
import { Editor } from "@tiptap/core"
import { StarterKit } from "@tiptap/starter-kit"
import { TaskList } from "@tiptap/extension-list"
import { Markdown } from "@tiptap/markdown"
import { NestedTaskItem } from "./task-item.js"
import { tokenizeTaskList } from "./task-list.js"
import { keepsStructure, withoutTrailingBlanks } from "./list-structure.js"

const { markdownTokenizer } = TaskList.config
const list = TaskList.extend({
  markdownTokenizer: {
    ...markdownTokenizer,
    tokenize: (source, tokens, lexer) => tokenizeTaskList(markdownTokenizer.tokenize, source, tokens, lexer)
  }
})

function rewrite(source) {
  const editor = new Editor({
    element: null,
    content: { type: "doc", content: [{ type: "paragraph" }] },
    extensions: [StarterKit.configure({ trailingNode: false }), list, NestedTaskItem, Markdown]
  })
  editor.commands.setContent(editor.markdown.parse(source), { errorOnInvalidContent: true })
  return editor.getMarkdown()
}

test("番号付きリストの中のチェック項目を、並んだまま書き戻す", () => {
  for (const source of [
    "1. 番号\n   - [ ] 一\n   - [ ] 二",
    "1. 番号\n   - [ ] 一\n     - [x] 子\n   - [ ] 二\n2. 次",
    "1. 番号\n   - [ ] 一\n     続き\n   - [ ] 二",
    "10. 番号\n    - [ ] 一\n    - [ ] 二",
    "> 1. 番号\n>    - [ ] 一\n>    - [ ] 二"
  ]) assert.equal(rewrite(source), source)
  assert.equal(rewrite("1. 番号\n\n   - [ ] 一\n\n   - [ ] 二"), "1. 番号\n   - [ ] 一\n   - [ ] 二")
})

test("1文字だけ字下げしたチェック項目を子にしない", () => {
  assert.equal(rewrite("- [ ] 一\n - [ ] 二"), "- [ ] 一\n- [ ] 二")
})

test("読み取った範囲の原文をそのまま返す", () => {
  const lexer = { inlineTokens: text => [text], blockTokens: text => [text] }
  const read = source => tokenizeTaskList(markdownTokenizer.tokenize, source, [], lexer).raw
  for (const end of ["", "\n", "\n   続き\n", "\n\n本文\n", "\n\n\n - [ ] 三\n"]) {
    const source = "- [ ] 一\n - [ ] 二" + end
    const raw = read(source)
    assert.ok(source.startsWith(raw), source)
    // 字下げのない同じ文書を、標準の処理が読み取る行数と一致する。
    assert.equal(raw.split("\n").length, read(source.replace(/^ /gm, "")).split("\n").length, source)
  }
})

test("書き戻しで変わる構造だけを見分ける", () => {
  const same = [
    ["* a\n* b", "- a\n- b"],
    ["- a\n\n- b", "- a\n- b"],
    ["1. a\n1. b", "1. a\n2. b"],
    ["- [ ] a\n    - [ ] b", "- [ ] a\n  - [ ] b"],
    ["- a\n\n  1. b", "- a\n  1. b"]
  ]
  const changed = [
    ["1. a\n   - [ ] b\n   - [ ] c", "1. a\n   - [ ] b\n     - [ ] c"],
    ["- a\n\n  ---\n- b", "- a\n  ---\n- b"],
    ["- a\n\n  2. b", "- a\n  2. b"],
    ["- a\n\n  b", "- a\n  b"],
    ["- [ ] a", "- [x] a"]
  ]
  for (const [source, rendered] of same) assert.ok(keepsStructure(source, rendered), source)
  for (const [source, rendered] of changed) assert.ok(!keepsStructure(source, rendered), source)
})

test("項目の末尾の空の段落だけを取り除く", () => {
  const text = { type: "paragraph", content: [{ type: "text", text: "あ" }] }
  const blank = { type: "paragraph", content: [] }
  const list = (type, ...items) => ({ type, content: items.map(content => ({ type: type === "taskList" ? "taskItem" : "listItem", content })) })
  assert.deepEqual(withoutTrailingBlanks(list("bulletList", [text, blank, blank], [text])), list("bulletList", [text], [text]))
  assert.deepEqual(withoutTrailingBlanks(list("taskList", [text, blank])), list("taskList", [text]))
  assert.deepEqual(withoutTrailingBlanks(list("bulletList", [text, list("orderedList", [text, blank]), blank])),
    list("bulletList", [text, list("orderedList", [text])]))
  // 空の項目と、途中の空の段落は残す。
  assert.deepEqual(withoutTrailingBlanks(list("bulletList", [blank], [text, blank, text])), list("bulletList", [blank], [text, blank, text]))
})
