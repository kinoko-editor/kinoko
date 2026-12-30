import { test } from "node:test"
import assert from "node:assert/strict"
import { EditorState } from "@codemirror/state"
import { source, lineBreaks } from "./line-breaks.js"
import { textChanges } from "./text-changes.js"

for (const [name, original, next, expected, count] of [
  ["離れた2か所と混在改行", "予約\r\n間\n空\r\n予約\n", "貸出\n間\n空\n貸出\n", "貸出\r\n間\n空\r\n貸出\n", 2],
  ["行の追加", "a\r\nb\nc", "a\nb\n新\nc", "a\r\nb\n新\nc", 1],
  ["行内の一部", "前後の文\n次", "前と後の文\n次", "前と後の文\n次", 1],
  ["全削除", "a\nb", "", "", 1],
  ["変更なし", "a\r\nb", "a\nb", "a\r\nb", 0]
]) {
  test(name, () => {
    const state = EditorState.create({ doc: original, extensions: lineBreaks(original) })
    const changes = textChanges(state.doc.toString(), next)
    assert.equal(changes.length, count)
    assert.equal(source(state.update({ changes }).state), expected)
  })
}
