import { test } from "node:test"
import assert from "node:assert/strict"
import { EditorState } from "@codemirror/state"
import { history, undo, redo } from "@codemirror/commands"
import { source, lineBreaks } from "./line-breaks.js"

for (const [original, changes, expected] of [
  ["甲\r\n乙\n丙\r\n", { from: 2, to: 3, insert: "日本語" }, "甲\r\n日本語\n丙\r\n"],
  ["a\r\nb\nc", { from: 1, to: 2 }, "ab\nc"],
  ["a\nb\r\nc", { from: 3, insert: "\n新" }, "a\nb\n新\r\nc"],
  ["a\nb", { from: 0, insert: "先\n" }, "先\na\nb"],
  ["", { from: 0, insert: "a\nb" }, "a\r\nb"],
  ["a\r\nb\nc", [{ from: 0, insert: "始" }, { from: 5, insert: "\n" }], "始a\r\nb\nc\n"]
]) {
  test(JSON.stringify(original) + " → " + JSON.stringify(expected), () => {
    const target = {
      state: EditorState.create({ doc: original, extensions: [history(), lineBreaks(original)] }),
      dispatch: transaction => { target.state = transaction.state }
    }
    target.dispatch(target.state.update({ changes }))
    assert.equal(source(target.state), expected)
    assert.ok(undo(target))
    assert.equal(source(target.state), original)
    assert.ok(redo(target))
    assert.equal(source(target.state), expected)
  })
}

test("改行のない文書に入れる改行は、画面側で指定できる", () => {
  globalThis.kinokoNewLine = "\n"
  try {
    const insert = text => {
      const state = EditorState.create({ doc: text, extensions: [lineBreaks(text)] })
      return source(state.update({ changes: { from: 0, insert: "a\n" } }).state)
    }
    assert.equal(insert(""), "a\n")
    // 既存の文書では、元の改行を優先する。
    assert.equal(insert("b\r\nc"), "a\r\nb\r\nc")
  } finally {
    delete globalThis.kinokoNewLine
  }
})
