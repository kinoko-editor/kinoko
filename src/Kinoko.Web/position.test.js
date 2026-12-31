import { test } from "node:test"
import assert from "node:assert/strict"
import { lineAt, topAt, ordered } from "./position.js"

const anchors = ordered([[0, 24], [1, 60], [2, 80], [6, 280], [7, 300]])

test("行と高さを相互に変換する", () => {
  for (const line of [0.5, 1, 1.25, 2, 4, 6.5, 7])
    assert.ok(Math.abs(lineAt(anchors, topAt(anchors, line)) - line) < 1e-9)
})

test("文書の先頭は余白を含めて先頭に戻す", () => {
  assert.equal(lineAt(anchors, 0), 0)
  assert.equal(lineAt(anchors, 12), 0)
  assert.equal(topAt(anchors, 0), 0)
})

test("範囲外と空文書を端に丸める", () => {
  assert.equal(lineAt(anchors, 9999), 7)
  assert.equal(topAt(anchors, 9999), 300)
  assert.equal(lineAt(ordered([]), 50), 0)
  assert.equal(topAt(ordered([]), 3), 0)
})

test("順序が逆転した基準を除く", () => {
  assert.deepEqual(ordered([[5, 10], [2, 30], [6, 40], [8, 35]]), [[0, 0], [5, 10], [6, 40]])
})
