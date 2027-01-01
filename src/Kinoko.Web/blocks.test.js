import { test } from "node:test"
import assert from "node:assert/strict"
import { escapeUnderlines, replaceBlocks } from "./blocks.js"

const paragraph = text => ({ text, type: { name: "paragraph" }, content: { size: text.length }, eq(other) { return text === other.text } })
const block = (text, gap) => ({ node: paragraph(text), raw: text, gap })

function edit(blocks, texts) {
  const result = replaceBlocks(blocks, texts.map(paragraph), node => node.text)
  return result && result.map(({ raw, gap }) => raw + gap).join("")
}

test("文書の最後に足した段落を、前の段落と空行で分ける", () => {
  assert.equal(edit([block("あ", "\n")], ["あ", "い"]), "あ\n\nい\n")
  assert.equal(edit([block("あ", "")], ["あ", "い"]), "あ\n\nい")
  assert.equal(edit([block("あ", "\n\n")], ["あ", "い"]), "あ\n\nい\n\n")
  assert.equal(edit([block("あ", "\n")], ["あ。", "い"]), "あ。\n\nい\n")
})

test("空の段落を改行1つとして書き、足して消すと元に戻る", () => {
  const original = [block("あ", "\n\n"), block("次", "\n")]
  let blocks = original
  const sources = []
  for (const texts of [["あ", "", "次"], ["あ", "", "", "次"], ["あ", "", "い", "次"], ["あ", "", "次"], ["あ", "次"]]) {
    blocks = replaceBlocks(blocks, texts.map(paragraph), node => node.text)
    sources.push(blocks.map(({ raw, gap }) => raw + gap).join(""))
  }
  assert.deepEqual(sources, ["あ\n\n\n次\n", "あ\n\n\n\n次\n", "あ\n\n\nい\n\n次\n", "あ\n\n\n次\n", "あ\n\n次\n"])
})

test("最後の段落を消しても、末尾の改行を保つ", () => {
  assert.equal(edit([block("あ", "\n\n"), block("い", "\n")], ["あ"]), "あ\n")
  assert.equal(edit([block("あ", "\n\n"), block("い", "")], ["あ"]), "あ")
})

test("変更していないブロックの原文と空行を保つ", () => {
  const blocks = [block("あ", "\n\n\n"), block("い", "\n"), block("う", "\n\n")]
  assert.equal(edit(blocks, ["あ", "い。", "う"]), "あ\n\n\nい。\nう\n\n")
  assert.equal(edit(blocks, ["あ。", "い", "う。"]), "あ。\n\n\nい\nう。\n\n")
  assert.equal(edit(blocks, ["あ", "い", "う"]), null)
  assert.deepEqual(blocks.map(({ gap }) => gap), ["\n\n\n", "\n", "\n\n"])
})

test("段落の途中の記号だけの行を、見出しの下線にしない", () => {
  assert.equal(escapeUnderlines("あ  \n==="), "あ  \n\\===")
  assert.equal(escapeUnderlines("あ\n--\nい"), "あ\n\\--\nい")
  for (const text of ["===", "あ\n= い", "あ\n- い", "あ\n\\==="]) assert.equal(escapeUnderlines(text), text)
})
