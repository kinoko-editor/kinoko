import hljs from "highlight.js/lib/common"
import dockerfile from "highlight.js/lib/languages/dockerfile"
import dos from "highlight.js/lib/languages/dos"
import powershell from "highlight.js/lib/languages/powershell"

hljs.registerLanguage("dockerfile", dockerfile)
hljs.registerLanguage("dos", dos)
hljs.registerLanguage("powershell", powershell)

// 言語名が書かれたコードだけを色分けし、推測はしない。非常に長いコードは表示の速さを優先する。
for (const code of document.querySelectorAll("pre > code[class*='language-']")) {
  const name = [...code.classList].find(value => value.startsWith("language-")).slice("language-".length)
  const text = code.textContent
  if (!hljs.getLanguage(name) || text.length > 100000) continue
  code.innerHTML = hljs.highlight(text, { language: name, ignoreIllegals: true }).value
}
