import { test } from "node:test"
import assert from "node:assert/strict"
import { StarterKit } from "@tiptap/starter-kit"
import { TableKit } from "@tiptap/extension-table"
import { MarkdownManager } from "@tiptap/markdown"
import { boundTableStart, firstTwoLines } from "./table-start.js"

const BoundedKit = TableKit.extend({
  addExtensions() {
    return this.parent().map(extension => extension.name === "table"
      ? extension.extend({ markdownTokenizer: boundTableStart(extension.config.markdownTokenizer) }) : extension)
  }
})
const standard = new MarkdownManager({ extensions: [StarterKit, TableKit] })
const bounded = new MarkdownManager({ extensions: [StarterKit, BoundedKit] })
const plain = value => JSON.parse(JSON.stringify(value))

test("先頭の2行だけを返す", () => {
  assert.equal(firstTwoLines("a\nb\nc\n"), "a\nb")
  assert.equal(firstTwoLines("a\nb"), "a\nb")
  assert.equal(firstTwoLines("a\n\nb"), "a\n")
  assert.equal(firstTwoLines(""), "")
})

test("無作為に組み合わせた文書でも標準の処理と同じ結果になる", () => {
  const lines = ["| a | b |", "|---|---|", "| `x|y` | 1 |", "a | b", "--- | ---", "---", "", "", "本文", "- 項目", "1. 番号", "> | a |", "> |---|", "# 見出し", "```", "  | c |"]
  let seed = 7
  const next = limit => (seed = seed * 48271 % 2147483647) % limit
  for (let i = 0; i < 4000; i++) {
    const text = Array.from({ length: 1 + next(12) }, () => lines[next(lines.length)]).join("\n") + (next(2) ? "\n" : "")
    assert.deepEqual(plain(bounded.instance.lexer(text)), plain(standard.instance.lexer(text)), JSON.stringify(text))
  }
})

test("長い文書でも読み取りが極端に遅くならない", () => {
  const text = "段落です。\n\n".repeat(20000)
  const start = performance.now()
  bounded.instance.lexer(text)
  assert.ok(performance.now() - start < 2000)
})
