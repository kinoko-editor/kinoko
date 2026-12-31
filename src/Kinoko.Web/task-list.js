// タスクリストになり得る先頭部分を返す。先頭がタスク項目でなければ空文字を返す。
// 直前の空行を含めると前のブロックとの間隔が失われるため、空行から始まる場合も対象外とする。
const item = /^\s*[-+*]\s+\[[ xX]\]\s/

export function taskListSource(source) {
  let start = 0
  let found = false
  while (start < source.length) {
    const newline = source.indexOf("\n", start)
    const end = newline < 0 ? source.length : newline
    const line = source.slice(start, end)
    if (item.test(line)) found = true
    else if (!found || (line.trim() && !/^\s/.test(line))) break
    start = end + 1
  }
  return found ? source.slice(0, start) : ""
}

// 番号付きリストの中では、標準の処理が2行目以降の字下げを1文字多く残し、並んだ項目を子として扱う。
// 1文字だけ深い項目はMarkdownでは子にならないため、字下げをそろえてから解析する。
export function tokenizeTaskList(tokenize, source, tokens, lexer) {
  const part = taskListSource(source)
  if (!part) return undefined
  const [first, ...rest] = part.split("\n")
  const filled = rest.filter(line => line.trim())
  const shifted = !/^\s/.test(first) && filled.every(line => /^\s/.test(line)) &&
    filled.some(line => /^ [-+*]\s+\[[ xX]\]\s/.test(line))
  if (!shifted) return tokenize(part, tokens, lexer)

  const token = tokenize([first, ...rest.map(line => line.replace(/^ /, ""))].join("\n"), tokens, lexer)
  if (!token) return undefined
  // 原文の長さで読み進めるため、使った行数から元の文字列を求める。
  const count = token.raw.split("\n").length
  const raw = part.split("\n").slice(0, count).join("\n")
  return { ...token, raw }
}
