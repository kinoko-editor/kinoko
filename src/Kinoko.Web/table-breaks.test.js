import { test } from "node:test"
import assert from "node:assert/strict"
import { withoutTableBreaks } from "./table-breaks.js"

const table = cell => `| a |\n| --- |\n| ${cell} |`
const check = (cell, type = "table") => withoutTableBreaks({ type }, table(cell))

test("表の改行だけを除く", () => {
  for (const tag of ["<br>", "<br/>", "<br />", "<BR>", "<Br />"]) assert.equal(check(`b${tag}c`), table("bc"))
  assert.equal(check("b<br><br>c"), table("bc"))
  assert.equal(check("`b<br>c`"), table("`bc`"))
  assert.equal(check("b\\\\<br>c"), table("b\\\\c"))
})

test("表の中のほかのHTMLを残す", () => {
  for (const cell of ['b<br onclick="alert(1)">c', "b<br class=x />c", "b</br>c", "b<br  />c", "<script>alert(1)</script>", "<b>c</b>", "<!-- c -->", "b\\<br>c"]) {
    assert.equal(check(cell), table(cell))
  }
  assert.equal(check("b<br><img src=x onerror=alert(1)>"), table("b<img src=x onerror=alert(1)>"))
})

test("表の外では原文のまま返す", () => {
  for (const type of ["paragraph", "list", "blockquote", "heading", "html"]) assert.equal(check("b<br>c", type), table("b<br>c"))
})
