import test from "node:test"
import assert from "node:assert/strict"
import { isOpenFence, splitGap } from "./blank-lines.js"

test("段落の区切りを超えた空行を1つずつに分ける", () => {
  assert.deepEqual(splitGap(""), [""])
  assert.deepEqual(splitGap("\n"), ["\n"])
  assert.deepEqual(splitGap("\n\n"), ["\n\n"])
  assert.deepEqual(splitGap("\n\n\n\n"), ["\n\n", "\n", "\n"])
  assert.deepEqual(splitGap("\n\n", true), ["\n", "\n"])
})

test("空行にある空白を失わない", () => {
  const gap = "\n  \n\t\n \n  "
  assert.deepEqual(splitGap(gap), ["\n  \n", "\t\n", " \n  "])
  assert.equal(splitGap(gap).join(""), gap)
})

test("閉じていないコードブロックを見分ける", () => {
  assert.equal(isOpenFence("```js\na\n```"), false)
  assert.equal(isOpenFence("```js\na"), true)
  assert.equal(isOpenFence("````\na\n```"), true)
  assert.equal(isOpenFence("```"), true)
  assert.equal(isOpenFence("本文"), false)
})
