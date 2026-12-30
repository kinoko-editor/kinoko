import { basicSetup } from "codemirror"
import { EditorState, Compartment } from "@codemirror/state"
import { EditorView } from "@codemirror/view"
import { undo, redo, isolateHistory } from "@codemirror/commands"
import { markdown } from "@codemirror/lang-markdown"

import { source, lineBreaks } from "./line-breaks.js"

import { openRich, richElement, richPosition, format, updateSource } from "./rich.js"

const host = window.chrome.webview
const states = new Map()
const theme = new Compartment()
function createState(text) {
  return EditorState.create({
    doc: text,
    extensions: [
      basicSetup, markdown(), EditorView.lineWrapping,
      lineBreaks(text), theme.of([]),
      EditorView.contentAttributes.of({ "aria-label": "Markdown ソース編集", spellcheck: "false" }),
      EditorView.updateListener.of(update => {
        if (update.docChanged) host.postMessage({ id: current, source: source(update.state) })
      })
    ]
  })
}

let rich = false
const positions = new Map()
let current
const view = new EditorView({ parent: document.body })
richElement().hidden = true
let deferred
let composing = false
document.addEventListener("compositionstart", () => {
  if (rich) view.dispatch({ annotations: isolateHistory.of("before") })
  composing = true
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
    if (rich) view.dispatch({ annotations: isolateHistory.of("after") })
    host.postMessage({ composing: false })
  }, 0)
})

function show({ id, text, dark, rich: requested }) {
  if (rich && current) positions.set(current, richPosition())
  const reload = current !== id || rich !== requested
  rich = requested
  if (current !== id) {
    if (current) states.set(current, view.state)
    current = id
    view.setState(states.get(id) ?? createState(text))
    states.delete(id)
  }
  document.body.classList.toggle("dark", dark)
  view.dispatch({ effects: theme.reconfigure(EditorView.theme({}, { dark })) })
  view.dom.hidden = rich
  richElement().hidden = !rich
  if (rich) {
    if (reload) openRich(id, view.state.doc.toString(), value => updateSource(view, value, composing), positions.get(id))
    else richElement().focus()
    return
  }
  view.focus()
  view.dispatch({ effects: EditorView.scrollIntoView(view.state.selection.main.head) })
}

host.addEventListener("message", ({ data }) => {
  if (data.action === "close") {
    if (deferred?.id === data.id) deferred = null
    positions.delete(data.id)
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
  if (rich) {
    if (data.action === "undo" || data.action === "redo") {
      const selection = richPosition()
      if ((data.action === "undo" ? undo : redo)(view))
        openRich(current, view.state.doc.toString(), value => updateSource(view, value, composing), selection)
    } else if (data.action === "copy") {
      richElement().focus()
      document.execCommand("copy")
    } else format(data.action, data.text)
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
    if (command(view)) openRich(current, view.state.doc.toString(), value => updateSource(view, value, composing), selection)
    return
  }
  if (event.shiftKey) return
  if (event.ctrlKey && !event.altKey && ["KeyN", "KeyW", "KeyO", "Tab"].includes(event.code)) {
    event.preventDefault()
    host.postMessage({ key: event.code })
  }
}, true)
host.postMessage({ ready: true })
