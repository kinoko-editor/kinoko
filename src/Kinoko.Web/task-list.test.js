import { test } from "node:test"
import assert from "node:assert/strict"
import { StarterKit } from "@tiptap/starter-kit"
import { TableKit } from "@tiptap/extension-table"
import { TaskList, TaskItem } from "@tiptap/extension-list"
import { MarkdownManager } from "@tiptap/markdown"
import { taskListSource } from "./task-list.js"

test("タスク項目の範囲だけを返す", () => {
  assert.equal(taskListSource("本文\n- [ ] a\n"), "")
  assert.equal(taskListSource("- 項目\n- [ ] a\n"), "")
  assert.equal(taskListSource("- [ ] a\n  続き\n\n- [x] b\n次の段落\n"), "- [ ] a\n  続き\n\n- [x] b\n")
  assert.equal(taskListSource("\n\n- [ ] a\n"), "")
  assert.equal(taskListSource("  \n- [ ] a\n"), "")
})

test("直前の空行をタスクリストに含めない", () => {
  const { markdownTokenizer } = TaskList.config
  const list = TaskList.extend({
    markdownTokenizer: {
      ...markdownTokenizer,
      tokenize(source, tokens, lexer) {
        const part = taskListSource(source)
        return part ? markdownTokenizer.tokenize(part, tokens, lexer) : undefined
      }
    }
  })
  const { instance } = new MarkdownManager({ extensions: [StarterKit, TableKit, list, TaskItem] })
  const task = "- [ ] 項目\n"
  for (const before of ["", "本文です。", "# 見出し", "* 箇条書き", "| a |\n| --- |\n| b |"]) {
    for (const gap of ["\n", "\n\n", "\n\n\n\n", "\n  \n"]) {
      const source = before + gap + task
      const tokens = instance.lexer(source)
      assert.equal(tokens.map(token => token.raw).join(""), source)
      assert.equal(tokens.at(-1).type, "taskList", JSON.stringify(source))
      assert.equal(tokens.at(-1).raw, task, JSON.stringify(source))
    }
  }
})

test("空行から始まる場合を除き、範囲を限っても標準の処理と同じ結果になる", () => {
  const lexer = { inlineTokens: text => [text], blockTokens: text => [text] }
  const { tokenize } = TaskList.config.markdownTokenizer
  const lines = ["- [ ] a", "* [x] b", "  - [ ] 子", "    続き", " 1字下げ", "", "  ", "- 項目", "本文", "# 見出し", "- [ ] ", "- [ ]c", "\t- [X] タブ"]
  let seed = 1
  for (let i = 0; i < 20000; i++) {
    const source = Array.from({ length: 1 + i % 8 }, () => lines[(seed = seed * 48271 % 2147483647) % lines.length]).join("\n") + (i % 2 ? "\n" : "")
    const part = taskListSource(source)
    // 空行から始まる場合だけは、標準の処理と違って対象外とする。
    const expected = /^[^\S\n]*\n/.test(source) ? undefined : tokenize(source, [], lexer)
    assert.deepEqual(part ? tokenize(part, [], lexer) : undefined, expected, JSON.stringify(source))
  }
})
