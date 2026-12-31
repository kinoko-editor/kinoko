import { Marked } from "marked"

const marked = new Marked({ gfm: true })

// 閲覧側の解析では、1以外で始まる番号は空行がないと段落の続きになる。markedはリストとみなすため、別に数える。
function unseparatedLists(tokens) {
  let count = 0
  marked.walkTokens(tokens, ({ type, tokens: children }) => {
    if (type !== "list_item") return
    children.forEach((child, i) => {
      const previous = children[i - 1]
      if (child.type === "list" && child.ordered && child.start !== 1 &&
          ["text", "paragraph"].includes(previous?.type) && !/\n\s*\n$/.test(previous.raw)) count++
    })
  })
  return count
}

// 項目間の空行の有無と空白の違いは除き、段落の区切りは残す。
function structure(source) {
  const tokens = marked.lexer(source)
  const html = marked.parser(tokens)
    .replace(/<\/p>\s*<p>/g, "<hr class=\"paragraph\">")
    .replace(/<\/?p>/g, "")
    .replace(/\s*(<[^>]*>)\s*/g, "$1")
  return unseparatedLists(tokens) + html
}

// リッチ編集で書き戻したときに、項目の入れ子や種類が変わらないかを、編集部品とは別の解析で確かめる。
export function keepsStructure(source, rendered) {
  return structure(source) === structure(rendered)
}
