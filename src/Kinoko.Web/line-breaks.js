import { StateField, StateEffect } from "@codemirror/state"
import { invertedEffects } from "@codemirror/commands"

// CodeMirrorの文書内では改行を1文字で扱い、元の区切りを別に保持する。
const restore = StateEffect.define()
const breaks = StateField.define({
  create: () => [],
  update(previous, transaction) {
    for (const effect of transaction.effects) {
      if (effect.is(restore)) return effect.value
    }
    if (!transaction.docChanged) return previous
    const next = []
    let start = 0
    transaction.changes.iterChanges((from, to, _, __, inserted) => {
      const first = transaction.startState.doc.lineAt(from).number - 1
      const last = transaction.startState.doc.lineAt(to).number - 1
      for (let i = start; i < first; i++) next.push(previous[i])
      const separator = previous[first - 1] ?? previous[first] ?? globalThis.kinokoNewLine ?? "\r\n"
      for (let i = 1; i < inserted.lines; i++) next.push(separator)
      start = last
    })
    return next.concat(previous.slice(start))
  }
})

export function source(state) {
  const separators = state.field(breaks)
  let index = 0
  return state.doc.toString().replace(/\n/g, () => separators[index++])
}

export function lineBreaks(text) {
  return [
    breaks.init(() => text.match(/\r\n|\r|\n/g) ?? []),
    invertedEffects.of(tr => tr.docChanged ? [restore.of(tr.startState.field(breaks))] : [])
  ]
}
