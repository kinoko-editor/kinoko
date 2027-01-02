/**
 * 単体のURLを、閲覧と同じく文字として扱う。標準の処理ではリンクとして読み込み、その段落を編集したときに[URL](URL)へ書き換わる。
 */
export function keepPlainUrls(manager) {
  manager.instance.use({ tokenizer: { url() {} } })

  // URLの中の記号のうち、書式や文字参照にならないものは、そのまま書き出す。
  const encode = manager.encodeTextForMarkdown.bind(manager)
  manager.encodeTextForMarkdown = (text, ...rest) => {
    const encoded = encode(text, ...rest)
    // コードの中の文字は、標準の処理が書き換えない。
    if (encoded === text) return text
    return encoded.replace(/(?:https?:\/\/|www\.)[^\s<>]+/g, url => url
      .replace(/(?<=[\p{L}\p{N}])\\_(?=[\p{L}\p{N}])/gu, "_")
      .replace(/&amp;(?!#?[\p{L}\p{N}]+;)/gu, "&"))
  }
}
