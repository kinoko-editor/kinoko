// 本文のDOMを変えずに一致箇所を強調する。
export function paint(ranges, index) {
  const current = ranges[index]
  CSS.highlights.set("kinoko-match", new Highlight(...ranges.filter(range => range && range !== current)))
  CSS.highlights.set("kinoko-current", new Highlight(...(current ? [current] : [])))
}

export function reveal(range) {
  const box = range.getBoundingClientRect()
  if (box.top < 40 || box.bottom > innerHeight - 40) scrollBy(0, box.top - innerHeight / 2)
}

// 閲覧画面の表示文字列を、段落や表のセルごとに集める。
export function collect() {
  const inline = new Map()
  const owner = node => {
    let element = node.parentElement
    while (element !== document.body) {
      if (!inline.has(element)) inline.set(element, getComputedStyle(element).display.startsWith("inline"))
      if (!inline.get(element)) break
      element = element.parentElement
    }
    return element
  }
  const segments = []
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
  let last
  while (walker.nextNode()) {
    const node = walker.currentNode
    const element = owner(node)
    if (element !== last) segments.push({ text: "", nodes: [] })
    last = element
    const segment = segments.at(-1)
    segment.nodes.push({ node, start: segment.text.length })
    segment.text += node.data
  }
  return segments.filter(segment => segment.text.trim())
}

export function rangeIn(segment, start, length) {
  const locate = (offset, end) => {
    const part = segment.nodes.findLast(item => end ? item.start < offset : item.start <= offset)
    return [part.node, offset - part.start]
  }
  const range = document.createRange()
  range.setStart(...locate(start, false))
  range.setEnd(...locate(start + length, true))
  return range
}
