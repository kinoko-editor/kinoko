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

// 項目の間に続けて空けた空行は、閲覧では表示されない。編集部品は項目の末尾の空の段落として読み込むため、取り除いて表示をそろえる。
export function withoutTrailingBlanks(node) {
  if (!node.content) return node
  const content = node.content.map(withoutTrailingBlanks)
  if (["listItem", "taskItem"].includes(node.type)) {
    while (content.length > 1 && content.at(-1).type === "paragraph" && !content.at(-1).content?.length) content.pop()
  }
  return { ...node, content }
}

// リッチ編集で書き戻したときに、項目の入れ子や種類が変わらないかを、編集部品とは別の解析で確かめる。
export function keepsStructure(source, rendered) {
  return structure(source) === structure(rendered)
}
