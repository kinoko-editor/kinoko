// WebKitは変換の終わりを知らせた後に、変換に使ったキーを229として届ける。文書への操作ではないので、編集部品に渡さない。
addEventListener("keydown", event => {
  const view = document.querySelector(".tiptap")?.editor?.view
  if (event.keyCode === 229 && !event.isComposing && view?.dom.contains(event.target)) event.stopImmediatePropagation()
}, true)

// 編集部品はWebKitで確定後0.2秒以内のEnterを無視し、ブラウザーの不安定な改行に任せるため、先に処理する。
addEventListener("keydown", event => {
  const view = document.querySelector(".tiptap")?.editor?.view
  // 変換を確定するEnterは229で届くので対象にしない。
  if (!view?.dom.contains(event.target) || event.key !== "Enter" || event.keyCode !== 13 || event.isComposing || view.composing) return
  if (event.ctrlKey || event.metaKey || event.altKey) return
  view.domObserver.flush()
  if (!view.someProp("handleKeyDown", handle => handle(view, event))) return
  event.preventDefault()
  event.stopImmediatePropagation()
}, true)

// WebKitは、確認画面や操作バーから戻るとカーソルを本文の先頭へ移す。離れたときの位置に戻す。
{
  let left, returning
  const find = () => document.querySelector(".tiptap")?.editor?.view
  addEventListener("blur", event => {
    if (event.target !== window) return
    const state = find()?.state
    left = state && { doc: state.doc, selection: state.selection }
  }, true)
  addEventListener("focus", event => {
    if (event.target !== window) return
    const view = find(), place = left
    left = null
    // 離れている間に文書や表示を切り替えた場合は、切り替えた側の位置を使う。
    if (!place || view?.state.doc !== place.doc) return
    clearTimeout(returning)
    returning = setTimeout(() => {
      if (view.state.doc !== place.doc || document.activeElement !== view.dom) return
      if (!view.state.selection.eq(place.selection)) view.dispatch(view.state.tr.setSelection(place.selection))
      view.focus()
    }, 0)
  }, true)
  // 本文をクリックして戻った場合は、クリックした位置を使う。
  addEventListener("mousedown", () => clearTimeout(returning), true)
}
