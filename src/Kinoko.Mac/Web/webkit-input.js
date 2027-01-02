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
  let left, returning, waiting
  const find = () => document.querySelector(".tiptap")?.editor?.view
  const keep = () => {
    // 戻した直後にまた離れた場合は、WebKitが移した先頭ではなく、戻すはずだった位置を残す。
    if (returning && left) return
    const state = find()?.state
    left = state && { doc: state.doc, selection: state.selection }
  }
  const restore = () => {
    const view = find(), place = left, data = waiting
    left = waiting = returning = null
    // 離れている間に文書や表示を切り替えた場合は、切り替えた側の位置を使う。
    if (place && view.state.doc === place.doc && (data || document.activeElement === view.dom)) {
      if (!view.state.selection.eq(place.selection)) view.dispatch(view.state.tr.setSelection(place.selection))
      view.focus()
    }
    if (data) window.kinokoHost(data)
  }
  // 処理が遅れると、クリックは本文から離れた後に届く。離れた通知はもう来ないので、クリックした位置をここで控える。
  const keepClicked = () => {
    if (!document.hasFocus()) setTimeout(() => {
      if (document.hasFocus()) return
      find()?.domObserver.flush()
      keep()
    })
  }
  const schedule = delay => {
    clearTimeout(returning)
    returning = setTimeout(restore, delay)
  }
  addEventListener("blur", event => { if (event.target === window) keep() }, true)
  addEventListener("focus", event => { if (event.target === window) schedule(0) }, true)
  // 本文をクリックして戻った場合は、クリックした位置を使う。
  window.kinokoClicks = 0
  addEventListener("mousedown", event => {
    // アプリ側と同じく、右クリックは数えない。
    if (event.button === 0) window.kinokoClicks++
    clearTimeout(returning)
    left = returning = null
    keepClicked()
  }, true)
  addEventListener("mouseup", () => keepClicked(), true)

  // 操作バーから選んだ書式は、本文に戻って選択範囲を取り戻してから付ける。本文に戻る前に呼ぶ。
  window.kinokoHold = () => { if (!left || document.hasFocus()) keep() }
  // 検索や目次が本文の位置を変えた後に呼び、戻る位置を新しい位置に替える。
  window.kinokoMoved = () => {
    if (!left) return
    left = null
    keep()
  }
  window.kinokoFormat = data => {
    waiting = data
    schedule(document.hasFocus() ? 0 : 300)
  }
}
