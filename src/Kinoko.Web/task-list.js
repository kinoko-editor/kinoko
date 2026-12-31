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
