// 標準の処理は段落のたびに残りの全文を行へ分ける。表の開始の判定に使う先頭の2行だけを渡す。
export function firstTwoLines(source) {
  const first = source.indexOf("\n")
  const second = first < 0 ? -1 : source.indexOf("\n", first + 1)
  return second < 0 ? source : source.slice(0, second)
}

export function boundTableStart(tokenizer) {
  return { ...tokenizer, start: source => tokenizer.start(firstTwoLines(source)) }
}
