import { test } from "node:test"
import assert from "node:assert/strict"
import { TaskList } from "@tiptap/extension-list"
import { taskListSource } from "./task-list.js"

test("タスク項目の範囲だけを返す", () => {
  assert.equal(taskListSource("本文\n- [ ] a\n"), "")
  assert.equal(taskListSource("- 項目\n- [ ] a\n"), "")
  assert.equal(taskListSource("- [ ] a\n  続き\n\n- [x] b\n次の段落\n"), "- [ ] a\n  続き\n\n- [x] b\n")
})

test("範囲を限っても標準の処理と同じ結果になる", () => {
  const lexer = { inlineTokens: text => [text], blockTokens: text => [text] }
  const { tokenize } = TaskList.config.markdownTokenizer
  const lines = ["- [ ] a", "* [x] b", "  - [ ] 子", "    続き", " 1字下げ", "", "  ", "- 項目", "本文", "# 見出し", "- [ ] ", "- [ ]c", "\t- [X] タブ"]
  let seed = 1
  for (let i = 0; i < 20000; i++) {
    const source = Array.from({ length: 1 + i % 8 }, () => lines[(seed = seed * 48271 % 2147483647) % lines.length]).join("\n") + (i % 2 ? "\n" : "")
    const part = taskListSource(source)
    assert.deepEqual(part ? tokenize(part, [], lexer) : undefined, tokenize(source, [], lexer), JSON.stringify(source))
  }
})
