import { Editor, Node, Extension } from "@tiptap/core"
import { StarterKit } from "@tiptap/starter-kit"
import { TableKit } from "@tiptap/extension-table"
import { TaskList } from "@tiptap/extension-list"
import { Markdown } from "@tiptap/markdown"
import { Plugin, Selection, TextSelection } from "@tiptap/pm/state"
import { isolateHistory } from "@codemirror/commands"
import { ordered } from "./position.js"
import { textChanges } from "./text-changes.js"
import { tokenizeTaskList } from "./task-list.js"
import { keepsStructure, withoutTrailingBlanks } from "./list-structure.js"
import { withoutTableBreaks } from "./table-breaks.js"
import { boundTableStart } from "./table-start.js"
import { NestedTaskItem } from "./task-item.js"
import { keepPlainUrls } from "./plain-url.js"
import { escapeUnderlines, replaceBlocks } from "./blocks.js"
import { isOpenFence, splitGap } from "./blank-lines.js"
import { LineFormat, isolateLines } from "./line-format.js"
import { TableCells, cellPlace, cellPosition, maxCells, pasteCells, textRange } from "./table-cells.js"

// 読み取り専用ブロックの原文はHTMLとして解釈しない。
const protectedBlock = Node.create({
  name: "protectedBlock", group: "block", atom: true,
  addAttributes: () => ({ raw: { default: "", rendered: false } }),
  renderHTML: ({ node }) => ["pre", { class: "protected", contenteditable: "false" }, node.attrs.raw]
})

const localImage = Node.create({
  name: "localImage", group: "inline", inline: true, atom: true,
  markdownTokenName: "image",
  parseMarkdown: (token, helpers) => helpers.createNode("localImage", {
    path: token.href, alt: token.text, original: token.raw
  }),
  renderMarkdown: node => node.attrs.original ?? `![${node.attrs.alt}](${node.attrs.path})`,
  addAttributes: () => ({ path: { default: "" }, alt: { default: "" }, original: { default: null, rendered: false } }),
  renderHTML: ({ node }) => ["span", {}, node.attrs.alt],
  addNodeView() {
    return ({ node }) => {
      const dom = document.createElement("img")
      dom.alt = node.attrs.alt
      dom.title = node.attrs.path

      queueMicrotask(async () => {
        const data = await requestImage(node.attrs.path)
        if (data) dom.src = data
        else dom.alt = "［画像：" + node.attrs.alt + "］"
      })
      return { dom }
    }
  }
})

let requestNumber = 0
const imageRequests = new Map()
function requestImage(path) {
  return new Promise(resolve => {
    const request = ++requestNumber
    imageRequests.set(request, resolve)
    window.chrome.webview.postMessage({ id: owner, image: path, request })
  })
}

window.chrome.webview.addEventListener("message", ({ data }) => {
  if (data.action !== "imageResult") return
  imageRequests.get(data.request)?.(data.url)
  imageRequests.delete(data.request)
})

function protectedNodes(doc) {
  const nodes = []
  doc.descendants(node => {
    if (node.type.name === "protectedBlock") nodes.push(node)
  })
  return nodes
}

// 入力時に段落内の改行を強制改行へ変換させず、原文の改行のまま保つ。
const PreservingKit = StarterKit.extend({
  addExtensions() {
    return this.parent().map(extension => {
      if (extension.name === "heading") return extension.extend({ whitespace: "pre" })
      if (extension.name !== "paragraph") return extension
      const { renderMarkdown } = extension.config
      return extension.extend({ whitespace: "pre", renderMarkdown: (...args) => escapeUnderlines(renderMarkdown(...args)) })
    })
  }
})

// 標準の処理は段落ごとに残りの全文を調べるため、長い文書ではタスクリストの範囲だけを渡す。
const BoundedTaskList = TaskList.extend({
  markdownTokenizer: {
    ...TaskList.config.markdownTokenizer,
    tokenize(source, tokens, lexer) {
      return tokenizeTaskList(TaskList.config.markdownTokenizer.tokenize, source, tokens, lexer)
    }
  }
})

const BoundedTableKit = TableKit.extend({
  addExtensions() {
    return this.parent().map(extension => extension.name === "table"
      ? extension.extend({ markdownTokenizer: boundTableStart(extension.config.markdownTokenizer) }) : extension)
  }
})

const guard = Extension.create({
  name: "preserveMarkdown",
  addProseMirrorPlugins() {
    return [new Plugin({
      filterTransaction(transaction, state) {
        if (!owner || !transaction.docChanged) return true
        const before = protectedNodes(state.doc)
        const after = protectedNodes(transaction.doc)
        const valid = before.length === after.length && before.every((node, i) => node === after[i])
        if (!valid) notify("保護部分を変更するにはソース編集に切り替えてください。")
        return valid
      }
    })]
  }
})

function notify(message) {
  status.textContent = message
  status.hidden = !message
}

const status = document.createElement("div")
status.setAttribute("role", "status")
status.hidden = true
document.body.append(status)

let blocks = []
let owner
let sync
const editor = new Editor({
  element: document.body,
  extensions: [
    PreservingKit.configure({
      undoRedo: false, trailingNode: false,
      link: { openOnClick: false, autolink: false, linkOnPaste: false }
    }),
    BoundedTableKit, BoundedTaskList, NestedTaskItem, Markdown, localImage, protectedBlock, guard, LineFormat, TableCells
  ],
  editorProps: {
    attributes: { "aria-label": "Markdown リッチ編集", spellcheck: "false" },
    handleDOMEvents: {
      drop: (_, event) => { event.preventDefault(); return true },
      click: (_, event) => {
        if (event.target.closest("a")) event.preventDefault()
        return false
      }
    },
    handlePaste: (_, event) => {
      event.preventDefault()
      pasteText(event.clipboardData.getData("text/plain"))
      return true
    }
  },
  onUpdate: ({ transaction }) => {
    if (!transaction.docChanged || !owner) return
    const next = []
    editor.state.doc.forEach(node => next.push(node))
    const replaced = replaceBlocks(blocks, next, serializeBlock)
    if (!replaced) return
    blocks = replaced
    sync(blocks.map(block => block.raw + block.gap).join(""))
  }
})
keepPlainUrls(editor.markdown)

function serializeBlock(node) {
  if (node.type.name === "protectedBlock") return node.attrs.raw
  return editor.markdown.serialize(node.toJSON()).replace(/^\n+|\n+$/g, "")
}

function parseBlock(token, raw) {
  // 外部画像や参照形式を含む段落は原文を保護する。
  const images = [...raw.matchAll(/!\[[^\[\]\n]*\]\(([^\s()<>:\\]+)\)/g)]
  const unsafeImage = images.length !== raw.split("![").length - 1 ||
    images.some(match => match[1].startsWith("/") || match[1].split("/").includes(".."))
  const protect = () => ({ type: "protectedBlock", attrs: { raw } })
  const checked = withoutTableBreaks(token, raw)
  if ((token.type !== "code" && unsafeImage) || ["html", "def"].includes(token.type) || /^(?:mermaid|math)$/i.test(token.lang ?? "") ||
      (token.type !== "code" && /<[/!a-zA-Z]|\[\^|\$|^:::/m.test(checked))) return protect()

  let content
  try {
    content = editor.markdown.parse(raw).content
  } catch {
    return protect()
  }
  if (content?.length !== 1) return protect()
  if (content[0].type === "localImage") return { type: "paragraph", content }
  // 書き戻すと構造が変わるリストや引用は、編集で原文を壊さないよう保護する。
  if (["list", "taskList", "blockquote"].includes(token.type)) {
    const list = withoutTrailingBlanks(content[0])
    return keepsStructure(raw, editor.markdown.serialize(list)) ? list : protect()
  }
  return content[0]
}

export function openRich(id, text, commit, cursor, reveal = true) {
  document.querySelector("dialog[open]")?.close()
  owner = null
  notify("")
  const front = text.match(/^---[ \t]*\n[\s\S]*?^(?:---|\.\.\.)[ \t]*(?:\n+|$)/m)
  const prefix = front?.index === 0 ? front[0] : ""
  // 段落ごとの種類と原文だけを使うため、文書全体の行内の解析は行わない。
  const { Lexer, defaults } = editor.markdown.instance
  const tokens = new Lexer(defaults).blockTokens(text.slice(prefix.length))
  if (prefix) tokens.unshift({ type: "html", raw: prefix })
  const content = []
  blocks = []
  let offset = 0
  for (const token of tokens) {
    if (!text.startsWith(token.raw, offset)) break
    offset += token.raw.length
    if (token.type === "space" && blocks.length) {
      blocks.at(-1).gap += token.raw
      continue
    }
    const raw = token.raw.trimEnd()
    blocks.push({ raw, gap: token.raw.slice(raw.length) })
    content.push(raw ? parseBlock(token, raw) : { type: "paragraph" })
  }
  if (offset !== text.length) {
    const raw = text.slice(offset)
    blocks.push({ raw, gap: "" })
    content.push({ type: "protectedBlock", attrs: { raw } })
  }
  for (let i = blocks.length - 1; i >= 0; i--) {
    if (i === blocks.length - 1 && isOpenFence(blocks[i].raw)) continue
    const [gap, ...blanks] = splitGap(blocks[i].gap, i === 0 && tokens[0].type === "space")
    blocks[i].gap = gap
    blocks.splice(i + 1, 0, ...blanks.map(gap => ({ raw: "", gap })))
    content.splice(i + 1, 0, ...blanks.map(() => ({ type: "paragraph" })))
  }
  if (!content.length) {
    blocks.push({ raw: "", gap: "" })
    content.push({ type: "paragraph" })
  }
  try {
    editor.commands.setContent({ type: "doc", content }, { emitUpdate: false, errorOnInvalidContent: true })
  } catch (error) {

    blocks = [{ raw: text, gap: "" }]
    editor.commands.setContent({ type: "doc", content: [{ type: "protectedBlock", attrs: { raw: text } }] },
      { emitUpdate: false })
    notify("原文を保護しました。ソース編集で内容を確認してください。")
  }
  editor.state.doc.forEach((node, _, i) => { blocks[i].node = node })
  owner = id
  sync = commit
  if (cursor) {
    const position = cursor.cell && cellPosition(editor.state.doc, cursor.cell)
    selectRich(position ?? cursor.from, position ?? cursor.to)
  }
  editor.commands.focus(null, { scrollIntoView: reveal })
}

// 前回のリッチ編集から原文が変わっていなければ、組み立て直さずに表示できる。
export function hasRich(id, text) {
  return owner === id && text === blocks.map(block => block.raw + block.gap).join("")
}

// 表示していない間は本文を手放し、次に表示するときに原文から組み立て直す。
export function releaseRich() {
  owner = null
  blocks = []
  editor.commands.setContent({ type: "doc", content: [{ type: "paragraph" }] }, { emitUpdate: false })
}

export function richPosition() {
  return { ...textRange(editor.state.selection), cell: cellPlace(editor.state) }
}

export function selectRich(from, to) {
  const { doc, tr } = editor.state
  const $from = doc.resolve(Math.min(from, doc.content.size))
  const $to = doc.resolve(Math.min(to, doc.content.size))
  editor.view.dispatch(tr.setSelection(from === to ? Selection.near($from) : TextSelection.between($from, $to)))
}

function countLines(text) {
  let count = 0
  for (let i = text.indexOf("\n"); i >= 0; i = text.indexOf("\n", i + 1)) count++
  return count
}

export function richAnchors() {
  const anchors = []
  let line = 0
  let position = 0
  // nodeDOMは毎回先頭から探すため、長い文書では並び順で対応する要素を使う。
  const elements = editor.view.dom.children
  const direct = elements.length === blocks.length
  const scrolled = scrollY
  for (const [i, { raw, gap, node }] of blocks.entries()) {
    const box = (direct ? elements[i] : editor.view.nodeDOM(position))?.getBoundingClientRect?.()
    const lines = countLines(raw)
    if (box) anchors.push([line, box.top + scrolled], [line + lines + 1, box.bottom + scrolled])
    line += lines + countLines(gap)
    position += node.nodeSize
  }
  return ordered(anchors)
}

// カーソル位置に目印を入れて変換し、書式が変わらない場合だけ対応位置として扱う。
const marker = "\uE000"
const maxMappedBlock = 20000

function withoutMarker(node) {
  if (!node.content) return node
  const content = []
  for (const child of node.content) {
    if (child.type !== "text") content.push(withoutMarker(child))
    else if (child.text !== marker) content.push({ ...child, text: child.text.replace(marker, "") })
  }
  return { ...node, content }
}

function mapInBlock({ raw, node }, offset) {
  if (node.type.name === "protectedBlock" || raw.length > maxMappedBlock || raw.includes(marker)) return null
  let parsed
  try {
    const content = editor.markdown.parse(raw.slice(0, offset) + marker + raw.slice(offset)).content
    if (content?.length !== 1) return null
    parsed = editor.schema.nodeFromJSON(content[0])
    if (!editor.schema.nodeFromJSON(withoutMarker(content[0])).eq(node)) return null
  } catch {
    // 目印で構文が崩れる位置は対応なしとし、呼び出し元で近い位置を探す。
    return null
  }
  let found = null
  parsed.descendants((child, position) => {
    const index = child.isText ? child.text.indexOf(marker) : -1
    if (index >= 0) found = position + index + 1
  })
  return found
}

export function toRich(offset) {
  let start = 0
  let position = 0
  for (const [i, block] of blocks.entries()) {
    const length = block.raw.length + block.gap.length
    if (offset < start + length || i === blocks.length - 1) {
      const local = Math.min(offset - start, block.raw.length)
      // 見出しやリストの記号内では、直後の本文を対応位置とする。
      for (let next = local; next <= Math.min(local + 8, block.raw.length); next++) {
        const mapped = mapInBlock(block, next)
        if (mapped !== null) return position + mapped
      }
      return position + (block.node.isTextblock ? 1 : 0)
    }
    start += length
    position += block.node.nodeSize
  }
  return 0
}

export function toSource(position) {
  const $position = editor.state.doc.resolve(position)
  const index = $position.index(0)
  const start = blocks.slice(0, index).reduce((sum, block) => sum + block.raw.length + block.gap.length, 0)
  const block = blocks[index]
  if (!block || !$position.depth) return start
  const { raw, node } = block
  const inside = position - $position.before(1)
  const before = node.textBetween(0, inside - 1)
  let guess = 0
  for (const character of before) {
    const found = raw.indexOf(character, guess)
    if (found >= 0) guess = found + character.length
  }
  if (raw.length > maxMappedBlock) return start + guess
  const { parent, parentOffset } = $position
  const previous = parentOffset ? parent.textBetween(parentOffset - 1, parentOffset) : ""
  const following = parentOffset < parent.content.size ? parent.textBetween(parentOffset, parentOffset + 1) : ""
  const candidates = []
  for (let i = 0; i <= raw.length; i++) {
    if (i === guess || (previous ? raw[i - 1] === previous : following ? raw[i] === following : true)) candidates.push(i)
  }
  candidates.sort((a, b) => Math.abs(a - guess) - Math.abs(b - guess))
  const exact = candidates.slice(0, 60).find(candidate => mapInBlock(block, candidate) === inside)
  return start + (exact ?? guess)
}

export function richElement() { return editor.view.dom }

// 要素に直接フォーカスすると、ブラウザーが先頭に置いたカーソルで保持中の位置が上書きされることがある。
export function focusRich() { editor.view.focus() }

function editLink(image = false) {
  const dialog = document.createElement("dialog")
  dialog.innerHTML = `<form method="dialog">
    <strong>リンクの編集</strong>
    <label>表示文字<input name="label" required></label>
    <label>リンク先<input name="url" required></label>
    <button type="button">キャンセル</button> <button>適用</button>
  </form>`
  document.body.append(dialog)
  const form = dialog.querySelector("form")
  const label = form.elements.namedItem("label")
  const url = form.elements.namedItem("url")
  if (image) {
    dialog.querySelector("strong").textContent = "画像の挿入・編集"
    label.parentElement.firstChild.textContent = "代替テキスト"
    url.parentElement.firstChild.textContent = "文書からの相対パス"
    label.required = false
  } else editor.commands.extendMarkRange("link")
  const { from, to } = editor.state.selection
  label.value = image ? editor.getAttributes("localImage").alt ?? "" : editor.state.doc.textBetween(from, to)
  url.value = image ? editor.getAttributes("localImage").path ?? "" : editor.getAttributes("link").href ?? ""
  form.querySelector("button").onclick = () => dialog.close()
  label.oninput = url.oninput = () => url.setCustomValidity("")
  form.onsubmit = async event => {
    event.preventDefault()
    const href = url.value.trim()
    if (image) {
      if (!owner || /[\s()<>:\\]/.test(href) || /[\[\]\\]/.test(label.value) || !await requestImage(href)) {
        url.setCustomValidity("保存済み文書のフォルダー内にある20 MiB以下の画像を相対パスで指定してください。空白は%20で表します。")
        url.reportValidity()
        return
      }
      if (!dialog.open) return
      editor.commands.insertContentAt({ from, to }, { type: "localImage", attrs: { path: href, alt: label.value } })
      dialog.close()
      return
    }
    if (!href || /[\s()<>\\]/.test(href) || (/^[^/;?#]*:/.test(href) && !/^(https?:\/\/|mailto:)/i.test(href))) {
      url.setCustomValidity("リンク先は空白を含まない相対パス、https、http、mailtoで入力してください。")
      url.reportValidity()
      return
    }
    editor.commands.insertContentAt({ from, to }, {
      type: "text", text: label.value, marks: [{ type: "link", attrs: { href } }]
    })
    dialog.close()
  }
  dialog.onclose = () => {
    dialog.remove()
    editor.view.focus()
  }
  dialog.showModal()
}

function pasteText(text) {
  if (!text) return
  notify("")
  const { state, view } = editor
  const pasted = pasteCells(state, text)
  if (pasted?.tooLarge) {
    notify(`表が${maxCells.toLocaleString("ja-JP")}セルを超えるため、貼り付けませんでした。範囲を分けて貼り付けてください。`)
    return
  }
  view.dispatch((pasted?.transaction ?? state.tr.insertText(text)).scrollIntoView())
}

export function format(action, text) {
  notify("")
  editor.view.focus()
  if (/^(?:h[1-6]|bullet|ordered|task|quote|block)$/.test(action)) isolateLines(editor)
  const chain = editor.chain()
  switch (action) {
    case "paste": pasteText(text); return
    case "bold": chain.toggleBold(); break
    case "italic": chain.toggleItalic(); break
    case "strike": chain.toggleStrike(); break
    case "bullet": chain.toggleBulletList(); break
    case "ordered": chain.toggleOrderedList(); break
    case "task": chain.toggleTaskList(); break
    case "quote": chain.toggleBlockquote(); break
    case "rule": chain.setHorizontalRule(); break
    case "code": chain.toggleCode(); break
    case "block": chain.toggleCodeBlock(); break
    case "paragraph": chain.setParagraph(); break
    case "table":
      if (editor.isActive("table")) chain.addRowAfter()
      else chain.insertTable({ rows: 3, cols: 2, withHeaderRow: true })
      break
    case "column": chain.addColumnAfter(); break
    case "removeColumn": chain.deleteColumn(); break
    case "removeRow": chain.deleteRow(); break
    case "removeTable": chain.deleteTable(); break
    case "link": editLink(); return
    case "image": editLink(true); return
    default:
      if (!/^h[1-6]$/.test(action)) return
      chain.toggleHeading({ level: Number(action[1]) })
  }
  chain.run()
}

export function updateSource(view, text) {
  const changes = textChanges(view.state.doc.toString(), text)
  if (changes.length) view.dispatch({ changes, annotations: isolateHistory.of("full") })
}

export function richDocument() { return editor.state.doc }

// 文字以外の要素も1文字として数え、検索結果の位置をそのまま文書の位置に対応させる。
export function richSegments() {
  const segments = []
  editor.state.doc.descendants((node, position) => {
    if (node.type.name === "protectedBlock") segments.push({ position, text: node.attrs.raw, isProtected: true })
    if (!node.isTextblock) return true
    const text = node.textBetween(0, node.content.size, "", leaf => leaf.type.name === "hardBreak" ? "\n" : "\uFFFC")
    segments.push({ position, text, isProtected: false })
    return false
  })
  return segments
}

export function richRange({ position, isProtected }, start, length) {
  const range = document.createRange()
  if (isProtected) {
    const text = editor.view.nodeDOM(position).firstChild
    range.setStart(text, start)
    range.setEnd(text, start + length)
    return range
  }
  const from = editor.view.domAtPos(position + 1 + start, 1)
  const to = editor.view.domAtPos(position + 1 + start + length, -1)
  range.setStart(from.node, from.offset)
  range.setEnd(to.node, to.offset)
  return range
}

export function replaceRich(segments, edits) {
  const { tr } = editor.state
  for (const { segment, start, length, text } of edits.toReversed()) {
    const from = segments[segment].position + 1 + start
    tr.insertText(text, from, from + length)
  }
  editor.view.dispatch(tr)
}
