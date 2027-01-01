// 続けて空けた空行を、数どおりの空の段落として扱う。
// 段落の区切り（改行2つ）を超えた改行1つを、空の段落1つと数える。文書の先頭では、改行の数がそのまま空の段落の数になる。
export function splitGap(gap, leading = false) {
  const lines = gap.match(/[^\n]*\n|[^\n]+$/g) ?? []
  const count = lines.filter(line => line.endsWith("\n")).length
  const keep = leading ? 1 : 2
  if (count <= keep) return [gap]
  const rest = lines.slice(count).join("")
  const gaps = [lines.slice(0, keep).join(""), ...lines.slice(keep, count)]
  gaps[gaps.length - 1] += rest
  return gaps
}

// 閉じていないコードブロックの後の空行は、コードの一部なので分けない。
export function isOpenFence(raw) {
  const fence = raw.match(/^ {0,3}(`{3,}|~{3,})/)?.[1]
  if (!fence) return false
  const last = raw.split("\n").slice(1).at(-1)?.trim() ?? ""
  return last.length < fence.length || last !== fence[0].repeat(last.length)
}
