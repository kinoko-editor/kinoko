// 表では改行を属性のないbrで表す。\<br>のようにエスケープされたものは文字なので対象にしない。
const lineBreak = /(\\.)|<br(?: ?\/)?>/gi

// 保護が必要な記述を調べるための文字列を返す。表の改行は編集できるため除き、表以外は原文のまま返す。
export function withoutTableBreaks({ type }, raw) {
  return type === "table" ? raw.replace(lineBreak, (_, escaped) => escaped ?? "") : raw
}
