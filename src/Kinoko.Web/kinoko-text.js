import { Extension, Mark } from "@tiptap/core"
import { Plugin } from "@tiptap/pm/state"
import { readText, styleCss } from "./kinoko-settings.js"

// 編集部品に渡す間だけ、書式のコメントを文書で使わない文字の目印に替える。
const [open, middle, close] = ["\uE010", "\uE011", "\uE012"]
const marker = /<!--[ \t]*(\/?)(kinoko-[a-z]+)\b([^\n]*?)-->/g
const end = "<!-- /kinoko-text -->"

export const textPlacement = "文字の書式は、見出し、リスト、表、リンク、ほかの書式の中では使えません。"

/** 行頭のコメントが独立したHTMLと読まれて段落が分かれないよう、ブロックに分ける間だけ先頭の1文字を替える。長さは変わらない。 */
export function maskText(text) { return text.replace(/<(?=!--[ \t]*\/?kinoko-text\b[^\n]*?-->)/g, open) }

export function hasMarker(raw) { return raw.search(marker) >= 0 }

export function removeMarkers(raw) { return raw.replace(marker, (text, _, kind) => kind === "kinoko-text" ? "" : text) }

/** 1つの段落の書式を目印に替える。適用できない場合はreasonを返す。 */
export function encodeText(raw) {
  const fail = reason => ({ reason })
  const found = [...raw.matchAll(marker)]
  let text = ""
  let position = 0
  for (let i = 0; i < found.length; i += 2) {
    const [first, last] = [found[i], found[i + 1]]
    if (first[2] !== "kinoko-text") return fail(`対応していない種類の設定「${first[2]}」です。`)
    if (first[1]) return fail("文字の書式の開始がありません。")
    if (!last) return fail("文字の書式の終了がありません。")
    if (last[2] !== "kinoko-text") return fail(`対応していない種類の設定「${last[2]}」です。`)
    if (!last[1]) return fail("文字の書式の中に、別の書式があります。")
    if (last[3].trim()) return fail("文字の書式の終了が正しくありません。")
    try {
      readText(first[3])
    } catch (error) {
      return fail(error.message)
    }
    const inner = raw.slice(first.index + first[0].length, last.index)
    if (inner.includes("\n")) return fail("文字の書式は、1行の中で閉じてください。")
    if (!inner) return fail("文字の書式の中に文字がありません。")
    text += raw.slice(position, first.index) + open + first[0] + middle + inner + close
    position = last.index + last[0].length
  }
  return { text: text + raw.slice(position), count: found.length / 2 }
}

/** 編集部品が読んだ段落で、目印がすべて平文の書式になったかを確かめる。 */
export function isPlainText(node, count) {
  let found = 0
  let previous
  for (const child of node.content ?? []) {
    if (/[\uE010-\uE012]/.test(child.text ?? "")) return false
    const mark = child.marks?.find(mark => mark.type === "kinokoText")
    if (mark && (child.type !== "text" || child.marks.length > 1)) return false
    // 続けて書いた同じ書式は、1つにまとまる。
    if (mark && mark.attrs.comment !== previous) found++
    previous = mark?.attrs.comment
  }
  return found > 0 && found <= count
}

export function textStyle(mark) { return readText(/kinoko-text\b([\s\S]*?)-->/.exec(mark.attrs.comment)[1]) }

export const KinokoText = Mark.create({
  name: "kinokoText",
  excludes: "_",
  inclusive: false,
  addAttributes: () => ({ comment: { default: "", rendered: false } }),
  renderHTML: ({ mark }) => ["span", { style: styleCss(textStyle(mark)) }, 0],
  markdownTokenName: "kinokoText",
  markdownTokenizer: {
    name: "kinokoText",
    level: "inline",
    start: source => source.indexOf(open),
    tokenize(source, _, lexer) {
      const match = /^\uE010([^\uE011]*)\uE011([^\uE012]*)\uE012/.exec(source)
      return match ? { type: "kinokoText", raw: match[0], comment: match[1], tokens: lexer.inlineTokens(match[2]) } : undefined
    }
  },
  parseMarkdown: (token, helpers) => helpers.applyMark("kinokoText", helpers.parseInline(token.tokens), { comment: token.comment }),
  renderMarkdown: (node, helpers) => node.attrs.comment + helpers.renderChildren(node) + end
})

/** 段落を見出しなどに変えた場合や、途中で改行した場合に、そこでは使えない書式を外す。 */
export const TextLimits = Extension.create({
  name: "kinokoTextLimits",
  addOptions: () => ({ notify: () => {} }),
  addProseMirrorPlugins() {
    const { notify } = this.options
    return [new Plugin({
      appendTransaction(transactions, _, { doc, schema, tr }) {
        const type = schema.marks.kinokoText
        if (!transactions.some(transaction => transaction.docChanged) || !doc.rangeHasMark(0, doc.content.size, type)) return null
        let isMoved = false
        doc.forEach((block, offset) => {
          if (block.type.name !== "paragraph") {
            if (!doc.rangeHasMark(offset, offset + block.nodeSize, type)) return
            isMoved = true
            tr.removeMark(offset, offset + block.nodeSize, type)
            return
          }
          block.forEach((child, start) => {
            if (!type.isInSet(child.marks)) return
            const from = offset + 1 + start
            if (!child.isText) tr.removeMark(from, from + child.nodeSize, type)
            for (const { index } of child.text?.matchAll(/\n/g) ?? []) tr.removeMark(from + index, from + index + 1, type)
          })
        })
        if (isMoved) notify(textPlacement + "書式を外しました。")
        return tr.docChanged ? tr : null
      }
    })]
  }
})
