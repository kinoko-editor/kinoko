// WebKitは段落の2行目以降で、カーソルを行間まで伸ばして描く。リッチ編集では文字の高さで描き直す。
(() => {
  const style = document.createElement("style")
  style.textContent = `.kinoko-caret{position:absolute;width:2px;margin-left:-1px;background:currentColor;pointer-events:none;z-index:1;animation:kinoko-blink 1.06s step-end infinite}
@keyframes kinoko-blink{50%{opacity:0}}`
  document.head.append(style)
  const caret = document.createElement("div")
  caret.className = "kinoko-caret"
  caret.hidden = true
  document.body.append(caret)
  let root, active = true, scheduled = false, atLineEnd = false, clickY = null, last = ""

  const edge = (rect, side) => rect && { x: side === "left" ? rect.left : rect.right, top: rect.top, bottom: rect.bottom }
  const ofText = (node, from, to, side) => {
    const range = document.createRange()
    range.setStart(node, from)
    range.setEnd(node, to)
    const rects = [...range.getClientRects()]
    return edge(side === "left" ? rects[0] : rects.at(-1), side)
  }
  const ofNode = (node, side) => {
    if (!node) return null
    if (node.nodeType === 3) return node.length ? side === "left" ? ofText(node, 0, 1, side) : ofText(node, node.length - 1, node.length, side) : null
    if (node.nodeName === "BR") return side === "left" ? edge(node.getClientRects()[0], side) : null
    if (node.nodeName === "IMG") return edge(node.getBoundingClientRect(), side)
    return ofNode(side === "left" ? node.firstChild : node.lastChild, side)
  }

  function locate(node, offset) {
    let before, after
    if (node.nodeType === 3) {
      before = offset ? ofText(node, offset - 1, offset, "right") : ofNode(node.previousSibling, "right")
      after = offset < node.length ? ofText(node, offset, offset + 1, "left") : ofNode(node.nextSibling, "left")
    } else {
      before = ofNode(node.childNodes[offset - 1], "right")
      after = ofNode(node.childNodes[offset], "left")
    }
    if (!before || !after) return before ?? after
    if (Math.abs(before.top - after.top) < 4 || after.top < before.bottom && before.top < after.bottom) return before
    // 折り返しの境目。行末への移動やクリックした行に合わせ、それ以外は次の行の先頭とする。
    if (clickY !== null) return clickY < (before.bottom + after.top) / 2 ? before : after
    return atLineEnd ? before : after
  }

  function draw() {
    scheduled = false
    root ??= document.querySelector(".tiptap")
    if (!root) return
    const selection = getSelection(), node = selection.focusNode
    const wanted = active && !root.hidden && selection.isCollapsed && node && root.contains(node) && document.activeElement === root
    const place = wanted ? locate(node, selection.focusOffset) : null
    // 位置が分からないときは、標準のカーソルに任せる。
    root.style.caretColor = place ? "transparent" : ""
    caret.hidden = !place
    if (!place) { last = ""; return }
    const element = node.nodeType === 3 ? node.parentElement : node
    const height = Math.min(place.bottom - place.top, parseFloat(getComputedStyle(element).fontSize) * 1.4)
    const key = [place.x + scrollX, place.bottom - height + scrollY, height].map(value => value.toFixed(1)).join()
    if (key === last) return
    last = key
    Object.assign(caret.style, { left: place.x + scrollX + "px", top: place.bottom - height + scrollY + "px", height: height + "px", animation: "none" })
    caret.offsetWidth
    caret.style.animation = ""
  }
  const update = () => { if (!scheduled) { scheduled = true; requestAnimationFrame(draw) } }
  const wake = () => { active = true; update() }

  addEventListener("keydown", event => {
    clickY = null
    if (!["Meta", "Shift", "Control", "Alt"].includes(event.key))
      atLineEnd = event.key === "End" || event.metaKey && event.key === "ArrowRight" || event.ctrlKey && event.code === "KeyE"
    wake()
  }, true)
  addEventListener("mousedown", event => { clickY = event.clientY; wake() }, true)
  addEventListener("blur", event => { if (event.target === window) active = false; update() }, true)
  for (const name of ["focus", "input", "compositionstart", "compositionupdate", "compositionend"]) addEventListener(name, wake, true)
  for (const name of ["scroll", "resize", "mouseup"]) addEventListener(name, update, true)
  document.addEventListener("selectionchange", update)
  new MutationObserver(records => { if (records.some(record => record.target !== caret)) update() })
    .observe(document.body, { childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ["hidden", "class"] })
})()
