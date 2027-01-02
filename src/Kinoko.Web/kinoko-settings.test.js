import { test } from "node:test"
import assert from "node:assert/strict"
import { createHash } from "node:crypto"
import { readFileSync } from "node:fs"
import { cellName, countCells, hashTable, readPage, readTable, readText, styleCss } from "./kinoko-settings.js"

const samples = new URL("../../tests/Kinoko.Markdown.Tests/Samples/", import.meta.url)

test("閲覧と同じ例で、同じ理由を返す", () => {
  for (const { kind, json: source, error } of JSON.parse(readFileSync(new URL("settings.json", samples), "utf8"))) {
    const json = source.replace("$", "0".repeat(64))
    const read = () => kind === "table" ? readTable(json, 3, 4) : kind === "text" ? readText(json) : readPage(json)
    if (error) assert.throws(read, { message: error }, source)
    else assert.doesNotThrow(read, source)
  }
})

test("照合値は標準のSHA-256と一致し、改行の違いを区別しない", () => {
  for (const length of [0, 1, 55, 56, 63, 64, 65, 1000]) {
    const text = "表".repeat(length) + "a"
    assert.equal(hashTable(text), createHash("sha256").update(text).digest("hex"))
  }
  assert.equal(hashTable("a\r\nb\rc"), hashTable("a\nb\nc"))
  const sample = readFileSync(new URL("sample.knmd", samples), "utf8")
  assert.equal(hashTable(sample.match(/^\|[\s\S]*?\|$(?=\n\n)/m)[0]), sample.match(/[0-9a-f]{64}/)[0])
})

test("番地とセルの数を数える", () => {
  assert.deepEqual([[0, 0], [9, 25], [0, 26], [0, 701], [0, 702]].map(cell => cellName(...cell)), ["A1", "Z10", "AA1", "ZZ1", "AAA1"])
  assert.deepEqual(["| a | b |", "a | b", "| a\\|b |", "| |", "|a|"].map(countCells), [2, 2, 1, 1, 1])
})

test("背景色だけのセルには、読める文字色を補う", () => {
  assert.equal(styleCss({ fill: "#E6F3EF" }), "background:#E6F3EF;color:#172f36")
  assert.equal(styleCss({ fill: "#174D46" }), "background:#174D46;color:#ffffff")
  assert.equal(styleCss({ bold: false, align: "right" }), "font-weight:normal;text-align:right")
})
