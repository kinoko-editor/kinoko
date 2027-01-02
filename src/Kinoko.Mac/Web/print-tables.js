// WebKitは表の行をページの境目で切ってしまう。見た目の幅を測ってから行を独立した箱に替え、行の途中で改ページしないようにする。
for (const table of document.querySelectorAll("table")) {
  const limit = table.parentElement.getBoundingClientRect().width
  // 列が狭いと、数字や英単語が1文字ずつ縦に並んでしまう。用紙に収まる限り、語の途中では折り返さない。
  table.style.overflowWrap = "break-word"
  if (table.getBoundingClientRect().width > limit + 1) table.style.overflowWrap = ""
  const rows = [...table.rows].map(row => [row, [...row.cells].map(cell => cell.getBoundingClientRect().width)])
  // 印刷では文字の幅がわずかに変わる。測った幅ちょうどでは折り返しが増えるため少し広げ、用紙を超える分は広い列から均等に引く。
  const columns = rows[0]?.[1].map(size => size + 2) ?? []
  const over = columns.reduce((sum, size) => sum + size, 0) - limit
  if (over > 0) {
    const widest = Math.max(...columns)
    const wide = columns.flatMap((size, i) => size > widest * 0.9 ? [i] : [])
    for (const i of wide) columns[i] -= over / wide.length
  }
  const width = columns.reduce((sum, size) => sum + size, 0)
  Object.assign(table.style, { display: "block", width: width + "px", overflow: "visible" })
  for (const group of [table.tHead, ...table.tBodies, table.tFoot]) if (group) group.style.display = "block"
  rows.forEach(([row], index) => {
    Object.assign(row.style, { display: "flex", breakInside: "avoid", marginTop: index ? "-1px" : "0" })
    columns.forEach((size, i) => {
      if (!row.cells[i]) return
      // 隣の枠線と1px重ね、二重に見えないようにする。
      Object.assign(row.cells[i].style, {
        display: "block", flex: "none", boxSizing: "border-box", width: size + (i ? 1 : 0) + "px", marginLeft: i ? "-1px" : "0"
      })
    })
  })
}
