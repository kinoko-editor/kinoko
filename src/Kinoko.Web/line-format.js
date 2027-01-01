import { Extension } from "@tiptap/core"
import { Plugin, TextSelection } from "@tiptap/pm/state"

const isBreak = node => node?.type.name === "hardBreak"

// リスト、表、見出しでは標準の動作を使う。
function isBody($pos) {
  return $pos.parent.type.name === "paragraph" && $pos.depth > 0 && ["doc", "blockquote"].includes($pos.node(-1).type.name)
}

// 選択中の行だけを1つの段落に切り離す。書式の変更を、同じ段落の前後の行に広げない。
export function isolateLines(editor) {
  const { state, view } = editor
  const { $from, $to } = state.selection
  if (!isBody($from) || !isBody($to)) return
  const breaks = $pos => {
    const found = []
    $pos.parent.forEach((node, offset) => { if (isBreak(node)) found.push($pos.start() + offset) })
    return found
  }
  const before = breaks($from).filter(position => position < $from.pos).at(-1)
  const after = breaks($to).find(position => position >= $to.pos)
  if (before === undefined && after === undefined) return
  const { tr } = state
  for (const position of [after, before]) if (position !== undefined) tr.delete(position, position + 1).split(position)
  const moved = before === undefined ? 0 : 1
  view.dispatch(tr.setSelection(TextSelection.create(tr.doc, $from.pos + moved, $to.pos + moved)))
}

// 段落の先頭で使える「# 」「- 」などの記号を、改行した行の先頭でも使えるようにする。
const marker = /^(?:#{1,6}|\s*[-+*]|\d+\.|>|```[a-z]*|~~~[a-z]*|\s*\[[ x]?\]) $|^---$/

export function startsBlock($from, text) {
  if (!isBody($from)) return false
  const lines = $from.parent.textBetween(0, $from.parentOffset, "", leaf => isBreak(leaf) ? "\n" : "\uFFFC").split("\n")
  return lines.length > 1 && marker.test(lines.at(-1) + text)
}

export const LineFormat = Extension.create({
  name: "lineFormat",
  priority: 1000,
  addProseMirrorPlugins() {
    const { editor } = this
    return [new Plugin({
      props: {
        handleTextInput(view, from, to, text) {
          if (from !== to || !view.state.selection.empty || !startsBlock(view.state.selection.$from, text)) return false
          isolateLines(editor)
          const position = view.state.selection.from
          if (!view.someProp("handleTextInput", handle => handle(view, position, position, text)))
            view.dispatch(view.state.tr.insertText(text))
          return true
        }
      }
    })]
  }
})
