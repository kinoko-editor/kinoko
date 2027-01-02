import { test } from "node:test"
import assert from "node:assert/strict"
import { StarterKit } from "@tiptap/starter-kit"
import { MarkdownManager } from "@tiptap/markdown"
import { keepPlainUrls } from "./plain-url.js"

const manager = new MarkdownManager({ extensions: [StarterKit] })
keepPlainUrls(manager)
const convert = text => manager.serialize(manager.parse(text)).trim()

test("単体のURLを含む段落は、変換しても文字のまま残る", () => {
  for (const text of ["前 https://example.com/a_b_c?d=1&e=2 後", "www.example.com/a_b", "a@example.com", "**太字** https://example.com/",
    "# 見出し https://example.com/", "- https://example.com/", "`https://example.com/a_b&amp;c`"])
    assert.equal(convert(text), text)
})

test("URLの中でも、書式や文字参照になる記号は文字として書き出す", () => {
  for (const text of ["https://example.com/\\_a\\_", "https://example.com/?a=1&amp;copy;", "https://example.com/\\*a\\*"]) {
    assert.equal(convert(text), text)
    assert.deepEqual(manager.parse(convert(text)), manager.parse(text))
  }
})

test("書式として書いたリンクは、リンクのまま残る", () => {
  const text = "[資料](https://example.com/a_b?c=1&d=2)"
  assert.match(JSON.stringify(manager.parse(text)), /"type":"link"/)
  assert.equal(convert(text), text)
})
