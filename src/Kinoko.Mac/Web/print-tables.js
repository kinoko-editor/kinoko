// 結合したセルの位置を、行と列の番号で調べる。
function findCells(rows) {
  const used = rows.map(() => [])
  return rows.map((row, r) => [...row.cells].map(cell => {
    let c = 0
    while (used[r][c]) c++
    const bottom = Math.min(rows.length, r + cell.rowSpan), right = c + cell.colSpan
    for (let y = r; y < bottom; y++) for (let x = c; x < right; x++) used[y][x] = true
    return { cell, top: r, left: c, bottom, right }
  }))
}

// 結合のある表では、縦の結合でつながる行を1つの箱にまとめる。行ごとに分けると、結合の下の行が左へずれるため。
function splitMergedTable(table, limit, pageHeight) {
  const rows = [...table.rows], cells = findCells(rows), all = cells.flat()
  const edges = []
  for (const { cell, left, right } of all) {
    const box = cell.getBoundingClientRect()
    edges[left] ??= box.left
    edges[right] ??= box.right
  }
  // どのセルの端にもならない列の境目は、前後の中間とする。
  for (let i = 1; i < edges.length; i++) {
    if (edges[i] !== undefined) continue
    let next = i
    while (edges[next] === undefined) next++
    edges[i] = edges[i - 1] + (edges[next] - edges[i - 1]) / (next - i + 1)
  }
  const scale = Math.min(1, limit / (edges.at(-1) - edges[0]))
  const sizes = edges.slice(1).map((edge, i) => (edge - edges[i]) * scale)
  const heights = rows.map(row => row.getBoundingClientRect().height)
  const groups = []
  let end = 0
  cells.forEach((row, r) => {
    if (r >= end) groups.push({ top: r, bottom: r + 1 })
    end = Math.max(end, r + 1, ...row.map(cell => cell.bottom))
    groups.at(-1).bottom = end
  })
  // 1ページに収まらない組は、行の境目で分ける。続きには、結合したセルの空の枠だけを置く。
  const pages = groups.flatMap(({ top, bottom }) => {
    const parts = [{ top, bottom: top + 1 }]
    let height = heights[top]
    for (let r = top + 1; r < bottom; r++) {
      if (height + heights[r] > pageHeight * 0.9) {
        parts.push({ top: r, bottom: r })
        height = 0
      }
      parts.at(-1).bottom = r + 1
      height += heights[r]
    }
    return parts
  })
  Object.assign(table.style, { display: "block", width: sizes.reduce((sum, size) => sum + size, 0) + "px", overflow: "visible" })
  for (const group of [table.tHead, ...table.tBodies, table.tFoot]) if (group) group.style.display = "block"
  for (const { top, bottom } of pages) {
    const grid = document.createElement("div")
    Object.assign(grid.style, {
      display: "grid", gridTemplateColumns: sizes.map(size => size + "px").join(" "),
      gridTemplateRows: heights.slice(top, bottom).map(height => `minmax(${height}px,auto)`).join(" ")
    })
    for (const item of all) {
      if (item.top >= bottom || item.bottom <= top) continue
      const cell = item.top < top ? item.cell.cloneNode(false) : item.cell
      const first = Math.max(item.top, top)
      Object.assign(cell.style, {
        display: "flex", flexDirection: "column", boxSizing: "border-box", height: "auto",
        gridRow: `${first - top + 1} / ${Math.min(item.bottom, bottom) - top + 1}`, gridColumn: `${item.left + 1} / ${item.right + 1}`,
        // 隣の枠線と1px重ね、二重に見えないようにする。
        marginLeft: item.left ? "-1px" : "0", marginTop: first ? "-1px" : "0",
        justifyContent: { top: "flex-start", bottom: "flex-end" }[getComputedStyle(item.cell).verticalAlign] ?? "center"
      })
      // 文字と改行が別々の箱に分かれないよう、セルの中身を1つにまとめる。
      if (cell === item.cell) {
        const content = document.createElement("div")
        content.append(...cell.childNodes)
        cell.append(content)
      }
      grid.append(cell)
    }
    const row = rows[top]
    row.replaceChildren(grid)
    Object.assign(row.style, { display: "block", height: "auto", breakInside: "avoid" })
  }
  const kept = new Set(pages.map(page => page.top))
  rows.forEach((row, r) => { if (!kept.has(r)) row.remove() })
}

// WebKitは表の行をページの境目で切ってしまう。見た目の幅を測ってから行を独立した箱に替え、行の途中で改ページしないようにする。
for (const table of document.querySelectorAll("table")) {
  const limit = table.parentElement.getBoundingClientRect().width
  // 列が狭いと、数字や英単語が1文字ずつ縦に並んでしまう。用紙に収まる限り、語の途中では折り返さない。
  table.style.overflowWrap = "break-word"
  if (table.getBoundingClientRect().width > limit + 1) table.style.overflowWrap = ""
  if (table.querySelector("[rowspan],[colspan]")) {
    splitMergedTable(table, limit, window.kinokoPageHeight ?? Infinity)
    continue
  }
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
