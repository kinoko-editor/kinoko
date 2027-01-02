// 空の段落は、原文では改行1つ分として数える。
function isBlank(node) {
  return node.type.name === "paragraph" && !node.content.size
}

/**
 * 変更したブロックだけを変換し、ほかは原文と空行を保つ。blocksは{ node, raw, gap }の配列で、gapは次のブロックまでの改行。
 * 変更がなければnullを返す。
 */
export function replaceBlocks(blocks, nodes, serialize) {
  let left = 0
  let right = 0
  while (left < nodes.length && left < blocks.length && nodes[left].eq(blocks[left].node)) left++
  while (right < Math.min(nodes.length, blocks.length) - left &&
         nodes.at(-1 - right).eq(blocks.at(-1 - right).node)) right++
  if (left === nodes.length && left === blocks.length) return null

  const head = blocks.slice(0, left)
  const old = blocks.slice(left, blocks.length - right)
  const tail = blocks.slice(blocks.length - right)
  const changed = nodes.slice(left, nodes.length - right)
  // 数が同じなら対応するブロックを比べ、間にある未変更の原文と空行を保つ。
  const previous = old.length === changed.length ? old : []
  const gapAfter = (node, block) => isBlank(node) ? "\n" : block && !isBlank(block.node) && block.gap || "\n\n"
  const replacement = changed.map((node, i) => previous[i]?.node.eq(node) ? previous[i] : {
    node, raw: serialize(node, previous[i]), gap: gapAfter(node, previous[i])
  })

  const last = head.at(-1)
  const ending = blocks.at(-1)?.gap ?? ""
  if (last && replacement.length) {
    // 末尾に足した段落が前とつながらないよう、空行がなければ補う。
    const separated = isBlank(last.node) ? last.gap : /\n[ \t]*\r?\n/.test(last.gap)
    if (!separated && (!old.length || !last.gap)) head[left - 1] = { ...last, gap: gapAfter(last.node) }
  } else if (last && !tail.length) head[left - 1] = { ...last, gap: ending }
  if (replacement.length) {
    const end = replacement.at(-1)
    // 文書の最後では、元の末尾の改行を引き継ぐ。
    replacement[replacement.length - 1] = { ...end, gap: tail.length ? gapAfter(end.node, old.at(-1)) : ending }
  }
  return head.concat(replacement, tail)
}

// 段落の2行目以降が「===」や「---」だけだと、前の行が見出しになるため、記号を文字として書く。
export function escapeUnderlines(text) {
  return text.replace(/(\n {0,3})(?=(?:=+|-+)[ \t]*(?:\n|$))/g, "$1\\")
}
