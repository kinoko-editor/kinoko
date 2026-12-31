import mermaid from "mermaid"

// 図の描画専用の画面で動かす。結果は画像としてだけ文書に渡す。
const host = window.chrome.webview

// 画像として表示しても元の大きさになるよう、寸法を明記する。
function withSize(svg) {
  const document = new DOMParser().parseFromString(svg, "image/svg+xml")
  const root = document.documentElement
  const [, , width, height] = (root.getAttribute("viewBox") ?? "").split(/[\s,]+/).map(Number)
  if (width > 0 && height > 0) {
    root.setAttribute("width", width)
    root.setAttribute("height", height)
    root.style.maxWidth = ""
  }
  return new XMLSerializer().serializeToString(document)
}

host.addEventListener("message", async ({ data: { id, code, dark } }) => {
  try {
    mermaid.initialize({
      startOnLoad: false,
      securityLevel: "strict",
      theme: dark ? "dark" : "default",
      fontFamily: '"Yu Gothic UI", sans-serif'
    })
    const { svg } = await mermaid.render(`kinoko-${id}`, code)
    host.postMessage({ id, svg: withSize(svg) })
  } catch (error) {
    const line = /\bline (\d+)/i.exec(error?.message)?.[1]
    host.postMessage({ id, error: `図の${line ? line + "行目の" : ""}記述を確認してください。` })
  } finally {
    document.body.replaceChildren()
  }
})
host.postMessage({ id: 0 })
