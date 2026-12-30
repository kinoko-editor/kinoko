// anchorsは[原文の行, 画面上の高さ]の昇順。表示方式が違っても行を共通の位置として使う。
export function lineAt(anchors, y) {
  const i = Math.max(0, anchors.findLastIndex(anchor => anchor[1] <= y))
  const [line, top] = anchors[i]
  const next = anchors[i + 1]
  return next ? line + (next[0] - line) * Math.max(0, y - top) / (next[1] - top) : line
}

export function topAt(anchors, line) {
  if (line <= 0) return 0
  const i = Math.max(0, anchors.findLastIndex(anchor => anchor[0] <= line))
  const [start, top] = anchors[i]
  const next = anchors[i + 1]
  return next ? top + (next[1] - top) * (line - start) / (next[0] - start) : top
}

// 脚注など、原文と表示の順序が異なる箇所は基準から外す。
export function ordered(anchors) {
  const result = [[0, 0]]
  for (const anchor of anchors) {
    const last = result.at(-1)
    if (anchor[0] >= last[0] && anchor[1] >= last[1]) result.push(anchor)
  }
  return result
}
