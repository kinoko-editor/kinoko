// 離れた変更をまとめて反映しても、間の行と改行形式に触れない差分を作る。
export function textChanges(old, text) {
  let start = 0
  let end = 0
  const limit = Math.min(old.length, text.length)
  while (start < limit && old[start] === text[start]) start++
  while (end < limit - start && old.at(-1 - end) === text.at(-1 - end)) end++
  const before = old.slice(start, old.length - end).split("\n")
  const after = text.slice(start, text.length - end).split("\n")
  if (before.length !== after.length)
    return [{ from: start, to: old.length - end, insert: after.join("\n") }]
  const changes = []
  let from = start
  before.forEach((line, i) => {
    const next = after[i]
    if (line !== next) {
      const shared = Math.min(line.length, next.length)
      let head = 0
      let tail = 0
      while (head < shared && line[head] === next[head]) head++
      while (tail < shared - head && line.at(-1 - tail) === next.at(-1 - tail)) tail++
      changes.push({ from: from + head, to: from + line.length - tail, insert: next.slice(head, next.length - tail) })
    }
    from += line.length + 1
  })
  return changes
}
