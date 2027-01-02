// 共通の編集画面はWebView2の通信を前提とするため、同じ形の窓口をWebKitに用意する。
(() => {
  const listeners = [], waiting = []
  const flush = () => {
    if (typeof window.invokeCSharpAction !== "function") return setTimeout(flush, 10)
    while (waiting.length) window.invokeCSharpAction(JSON.stringify(waiting.shift()))
  }
  const post = data => { waiting.push(data); flush() }
  window.chrome = { webview: { postMessage: post, addEventListener(_, listener) { listeners.push(listener) } } }
  window.kinokoHost = data => {
    // メニューは、リンクや画像の入力画面を開いている間も選べる。後ろの本文は変えず、表示を替えるときは入力をやめる。
    const dialog = document.querySelector("dialog[open]")
    if (dialog && (data.action === "release" || data.action === "show" && !data.rich)) dialog.close()
    else if (dialog && !["show", "close", "imageResult"].includes(data.action)) return
    for (const listener of listeners) listener({ data })
  }
  // 改行のない文書に入れる改行。Mac版の新規文書はLFとする。
  window.kinokoNewLine = "\n"

  // 共通の編集画面がWindows版のショートカットとして扱うキー。Mac版のショートカットは、メニューが先に受け取る。
  const windowsKeys = ["KeyF", "KeyG", "KeyH", "KeyN", "KeyO", "KeyP", "KeyS", "KeyW", "KeyY", "KeyZ"]
  addEventListener("keydown", event => {
    if (event.target.closest?.("dialog")) return
    const { code, metaKey, ctrlKey, altKey } = event
    // Option+数字は文字の入力、Control+英字はカーソルの移動などに使うため、macOSの標準の動きに任せる。
    if (altKey && !metaKey && !ctrlKey && ["Digit1", "Digit2", "Digit3"].includes(code) ||
        ctrlKey && !metaKey && !altKey && windowsKeys.includes(code)) event.stopImmediatePropagation()
  }, true)
})()
