import { basicSetup } from "codemirror"
import { EditorState, Compartment, StateEffect, StateField } from "@codemirror/state"
import { EditorView, Decoration } from "@codemirror/view"
import { undo, redo, isolateHistory } from "@codemirror/commands"
import { markdown } from "@codemirror/lang-markdown"

import { source, lineBreaks } from "./line-breaks.js"

import {
  openRich, hasRich, releaseRich, richElement, focusRich, richPosition, richAnchors, selectRich, toRich, toSource, format, updateSource,
  keepBlocks, richDocument, richSegments, richRange, replaceRich
} from "./rich.js"
import { paint, reveal } from "./dom-search.js"
import { darkHighlight } from "./dark-highlight.js"
import { lineAt, topAt } from "./position.js"

const host = window.chrome.webview
const states = new Map()
const theme = new Compartment()
const setMarks = StateEffect.define()
const marks = StateField.define({
  create: () => Decoration.none,
  update(value, transaction) {
    for (const effect of transaction.effects) if (effect.is(setMarks)) return effect.value
    return value.map(transaction.changes)
  },
  provide: field => EditorView.decorations.from(field)
})
function createState(text) {
  return EditorState.create({
    doc: text,
    extensions: [
      basicSetup, markdown(), EditorView.lineWrapping,
      lineBreaks(text), theme.of([]), marks,
      EditorView.contentAttributes.of({ "aria-label": "Markdown ソース編集", spellcheck: "false" }),
      EditorView.updateListener.of(update => {
        if (update.docChanged) host.postMessage({ id: current, source: source(update.state) })
      })
    ]
  })
}

let rich = false
let kinoko = false
// 両編集画面の対応する選択範囲。変更がなければ変換せずそのまま復元する。
const links = new Map()
let current
const view = new EditorView({ parent: document.body })
richElement().hidden = true
let deferred
let composing = false
// 変換中の文字は履歴に残さない。リッチ編集は確定した内容だけを渡し、ソース編集は取り消したら変換前の状態へ戻す。
let uncommitted
let beforeComposition
function commitRich(value) {
  if (composing) uncommitted = { id: current, value }
  else {
    uncommitted = null
    updateSource(view, value)
  }
}
function discardComposition() {
  const before = beforeComposition
  if (composing || !before) return
  beforeComposition = null
  if (rich || before.id !== current || before.state === view.state || !view.state.doc.eq(before.state.doc)) return
  const scroll = view.scrollSnapshot()
  view.setState(before.state)
  view.dispatch({ effects: scroll })
}
document.addEventListener("compositionstart", () => {
  if (!rich && !beforeComposition) beforeComposition = { id: current, state: view.state }
  composing = true
  if (rich) keepBlocks(true)
  host.postMessage({ composing: true })
})
document.addEventListener("compositionend", () => {
  composing = false
  setTimeout(() => {
    if (composing) return
    if (deferred) {
      const action = deferred
      deferred = null
      show(action)
    }
    if (uncommitted?.id === current) commitRich(uncommitted.value)
    host.postMessage({ composing: false })
  }, 0)
  // ソース編集の部品が、変換の終わりを本文へ反映するのを待つ。
  setTimeout(() => {
    discardComposition()
    if (!composing) keepBlocks(false)
  }, 80)
})

function rememberRich() {
  const { from, to } = richPosition()
  const link = links.get(current)
  if (link?.doc === view.state.doc && link.from === from && link.to === to) return
  view.dispatch({ selection: { anchor: toSource(from), head: toSource(to) } })
  links.set(current, { doc: view.state.doc, source: view.state.selection, from, to })
}

function restoreRich() {
  const { doc, selection } = view.state
  const link = links.get(current)
  const known = link?.doc === doc && link.source.eq(selection)
  const text = doc.toString()
  if (hasRich(current, text, kinoko)) {
    if (known) selectRich(link.from, link.to)
    focusRich()
  } else openRich(current, text, commitRich, known ? link : undefined, false, kinoko)
  if (!known) selectRich(toRich(selection.main.from), toRich(selection.main.to))
  links.set(current, { doc, source: selection, ...richPosition() })
}

// 下端などで要求した行まで移動できない場合も、操作されるまでは要求値を保持する。
let settled = { requested: 0 }

function topLine() {
  if (rich) return lineAt(richAnchors(), scrollY)
  if (view.scrollDOM.scrollTop <= 0) return 0
  const y = view.scrollDOM.getBoundingClientRect().top - view.documentTop
  const block = view.lineBlockAtHeight(y)
  const part = Math.min(1, Math.max(0, (y - block.top) / block.height))
  return view.state.doc.lineAt(block.from).number - 1 + part
}

function restoreLine(line) {
  const target = settled = { requested: line }
  if (rich) {
    scrollTo(0, topAt(richAnchors(), line))
    target.actual = topLine()
    return
  }
  // 画面外の行の高さは推定値のため、描画後に測り直して合わせる。
  const adjust = remaining => view.requestMeasure({
    read: () => {
      const number = Math.min(Math.floor(line) + 1, view.state.doc.lines)
      const block = view.lineBlockAt(view.state.doc.line(number).from)
      const y = view.scrollDOM.getBoundingClientRect().top - view.documentTop
      return line <= 0 ? -view.scrollDOM.scrollTop : block.top + (line - number + 1) * block.height - y
    },
    write: distance => {
      if (settled !== target) return
      view.scrollDOM.scrollTop += distance
      // 更新処理の中では配置を読めないため、終わってから確認する。
      setTimeout(() => {
        if (settled !== target) return
        if (remaining) adjust(remaining - 1)
        else target.actual = topLine()
      }, 0)
    }
  })
  adjust(3)
}

window.kinokoPosition = () => {
  if (!current) return null
  const line = settled.actual === undefined ? settled.requested : topLine()
  return { id: current, line: Math.abs(line - settled.actual) < 0.01 ? settled.requested : line }
}

// 検索した時点の本文を覚え、変わった後の古い位置を使わない。
let searched

window.kinokoSearch = {
  read() {
    if (!current || composing) return null
    const { from } = richPosition()
    const segments = rich ? richSegments() : [{ position: 0, text: view.state.doc.toString(), isProtected: false }]
    searched = { id: current, rich, doc: rich ? richDocument() : view.state.doc, segments }
    const segment = rich ? Math.max(0, segments.findLastIndex(item => item.position <= from)) : 0
    return {
      id: current,
      segments: segments.map(({ text, isProtected }) => ({ text, isProtected })),
      originSegment: segment,
      originOffset: rich ? Math.max(0, from - (segments[segment]?.position ?? 0) - 1) : view.state.selection.main.from
    }
  },
  isCurrent: () => !!searched && !composing && searched.id === current && searched.rich === rich &&
    searched.doc === (rich ? richDocument() : view.state.doc),
  mark(ranges, index, scroll) {
    if (!this.isCurrent()) return false
    // 検索による移動を、切替時の位置の復元で打ち消さない。
    if (scroll && ranges[index]) settled = { requested: 0, actual: -1 }
    if (rich) {
      const found = ranges.map(({ segment, start, length }) => richRange(searched.segments[segment], start, length))
      paint(found, index)
      if (scroll && found[index]) reveal(found[index])
      return true
    }
    const effects = [setMarks.of(Decoration.set(ranges.map(({ start, length }, i) =>
      Decoration.mark({ class: i === index ? "kinoko-current" : "kinoko-match" }).range(start, start + length))))]
    if (scroll && ranges[index]) effects.push(EditorView.scrollIntoView(ranges[index].start, { y: "center" }))
    view.dispatch({ effects })
    return true
  },
  replace(edits) {
    if (!this.isCurrent()) return false
    if (rich) replaceRich(searched.segments, edits)
    else view.dispatch({
      changes: edits.map(({ start, length, text }) => ({ from: start, to: start + length, insert: text })),
      annotations: isolateHistory.of("full")
    })
    return true
  },
  leave(range) {
    if (!current) return
    const valid = range && this.isCurrent()
    paint([], -1)
    view.dispatch({ effects: setMarks.of(Decoration.none) })
    if (rich) {
      const item = valid && searched.segments[range.segment]
      if (item) {
        const from = item.position + (item.isProtected ? 0 : 1 + range.start)
        selectRich(from, item.isProtected ? from : from + range.length)
      }
      focusRich()
    } else {
      if (valid) view.dispatch({ selection: { anchor: range.start, head: range.start + range.length } })
      view.focus()
    }
  }
}

window.kinokoGo = line => {
  if (!current || composing) return
  const from = view.state.doc.line(Math.min(line + 1, view.state.doc.lines)).from
  if (rich) {
    const position = toRich(from)
    selectRich(position, position)
    focusRich()
  } else {
    view.dispatch({ selection: { anchor: from } })
    view.focus()
  }
  restoreLine(line)
}

function applySpacing(spacing) {
  for (const [name, value] of Object.entries(spacing)) document.documentElement.style.setProperty(name, value)
}

// 行間などを変えても、見ている行を保つ。
window.kinokoSpacing = spacing => {
  const position = composing ? null : window.kinokoPosition()
  applySpacing(spacing)
  if (position) restoreLine(position.line)
}

function show({ id, text, dark, spacing, rich: requested, kinoko: isKinoko = false, line, caret }) {
  applySpacing(spacing)
  const reload = current !== id || rich !== requested || rich && kinoko !== isKinoko
  if (rich && current && reload) rememberRich()
  rich = requested
  kinoko = isKinoko
  if (current !== id) {
    if (current) states.set(current, view.state)
    current = id
    view.setState(states.get(id) ?? createState(text))
    states.delete(id)
  }
  document.body.classList.toggle("dark", dark)
  view.dispatch({ effects: theme.reconfigure([EditorView.theme({}, { dark }), dark ? darkHighlight : []]) })
  view.dom.hidden = rich
  richElement().hidden = !rich
  if (rich) {
    if (reload) restoreRich()
    else focusRich()
    restoreLine(line)
    return
  }
  view.focus()
  if (caret) {
    const target = view.state.doc.line(Math.min(caret.line, view.state.doc.lines))
    view.dispatch({ selection: { anchor: Math.min(target.from + caret.column - 1, target.to) } })
    line = Math.max(0, caret.line - 4)
  }
  restoreLine(line)
}

host.addEventListener("message", ({ data }) => {
  if (data.action === "close") {
    if (deferred?.id === data.id) deferred = null
    links.delete(data.id)
    states.delete(data.id)
    if (current === data.id) {
      current = null
      view.setState(EditorState.create())
    }
    return
  }
  if (data.action === "show") {
    if (composing) deferred = data
    else show(data)
    return
  }
  if (!current || composing) return
  // 書式などの入力画面を開いている間は、後ろの本文を変えない。
  const dialog = document.querySelector("dialog[open]")
  if (dialog && data.action !== "release") return
  if (data.action === "release") {
    dialog?.close()
    if (rich) rememberRich()
    rich = false
    releaseRich()
    return
  }
  if (rich) {
    if (data.action === "undo" || data.action === "redo") {
      const selection = richPosition()
      if ((data.action === "undo" ? undo : redo)(view))
        openRich(current, view.state.doc.toString(), commitRich, selection, true, kinoko)
    } else if (data.action === "copy") {
      focusRich()
      document.execCommand("copy")
    } else format(data.action, data.text, data.html)
    return
  }
  view.focus()
  if (data.action === "undo") undo(view)
  if (data.action === "redo") redo(view)
  if (data.action === "copy") document.execCommand("copy")
  if (data.action === "paste") view.dispatch(view.state.replaceSelection(data.text))
})

window.addEventListener("keydown", event => {
  if (event.target.closest?.("dialog")) return
  // モード要求だけは変換中もホストへ送り、確定・取消まで保留する。
  if (event.altKey && !event.ctrlKey && !event.shiftKey && /^Digit[123]$/.test(event.code)) {
    event.preventDefault()
    host.postMessage({ key: event.code })
    return
  }
  if (event.isComposing || composing) return
  if (rich && event.ctrlKey && !event.altKey && ["KeyZ","KeyY"].includes(event.code)) {
    event.preventDefault()
    event.stopImmediatePropagation()
    const selection = richPosition()
    const command = event.code === "KeyY" || event.shiftKey ? redo : undo
    if (command(view)) openRich(current, view.state.doc.toString(), commitRich, selection, true, kinoko)
    return
  }
  if (event.ctrlKey && !event.altKey && event.code === "KeyS") {
    event.preventDefault()
    host.postMessage({ key: event.shiftKey ? "Shift+KeyS" : "KeyS" })
    return
  }
  // 編集ライブラリ内蔵の検索画面は使わず、本体の画面を開く。
  if (event.code === "F3" || event.ctrlKey && event.code === "KeyG") {
    event.preventDefault()
    event.stopImmediatePropagation()
    return
  }
  if (event.shiftKey) return
  if (event.ctrlKey && !event.altKey && ["KeyF", "KeyH", "KeyP"].includes(event.code)) {
    event.preventDefault()
    event.stopImmediatePropagation()
    host.postMessage({ key: event.code })
    return
  }
  if (event.ctrlKey && !event.altKey && ["KeyN", "KeyW", "KeyO", "Tab"].includes(event.code)) {
    event.preventDefault()
    host.postMessage({ key: event.code })
  }
}, true)
host.postMessage({ ready: true })
