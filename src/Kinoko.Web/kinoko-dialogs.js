import { isColor } from "./kinoko-settings.js"

const palette = [
  ["黒", "#172F36"], ["白", "#FFFFFF"], ["赤", "#A02924"], ["青", "#1F4E9E"], ["緑", "#174D46"],
  ["薄い灰", "#E8ECEE"], ["薄い黄", "#FFF2CC"], ["薄い赤", "#FBE3E0"], ["薄い青", "#DCE9F7"], ["薄い緑", "#E6F3EF"]
]

function create(tag, properties = {}, ...children) {
  const element = Object.assign(document.createElement(tag), properties)
  element.append(...children)
  return element
}

// mixedは、選んだ範囲に複数の値があることを表す。変えた項目だけをchangesに入れるため、触れなければ元の値が残る。
function addField(form, { name, label, type, value = null, mixed = false, options, min, max, hint }, changes) {
  const change = next => { changes[name] = next }
  if (type === "choice") {
    const select = create("select", { name })
    if (mixed) select.append(create("option", { value: "", textContent: "（複数の値）" }))
    options.forEach(([text, item], i) => select.append(create("option", { value: String(i), textContent: text, selected: !mixed && item === value })))
    select.onchange = () => {
      if (select.value) change(options[Number(select.value)][1])
      else delete changes[name]
    }
    form.append(create("div", {}, create("label", {}, label, select)))
    return
  }
  const input = create("input", { name, value: mixed ? "" : value ?? "", autocomplete: "off" })
  input.placeholder = mixed ? "（複数の値）" : hint ?? "指定なし"
  if (type === "number") Object.assign(input, { type: "number", min, max, step: 1 })
  const read = () => {
    const text = input.value.trim()
    change(!text ? null : type === "number" ? Number(text) : type === "color" ? text.toUpperCase() : text)
    input.setCustomValidity(type === "color" && text && !isColor(text) ? "色は#RRGGBBの形で入力してください。" : "")
  }
  input.oninput = read
  const field = create("div", {}, create("label", {}, label, input))
  form.append(field)
  if (type !== "color") return
  const colors = create("div", { className: "swatches" })
  for (const [text, color] of [["指定なし", ""], ...palette]) {
    const button = create("button", { type: "button", title: text, ariaLabel: `${label}：${text}` })
    if (color) button.style.background = color
    else button.textContent = "なし"
    button.onclick = () => {
      input.value = color
      read()
    }
    colors.append(button)
  }
  field.append(colors)
}

/**
 * 入力や確認の画面を出し、選んだ操作と変更した項目を返す。取り消した場合はnull。
 * actionsは[表示, 値]の配列で、先頭を既定の操作とする。checkは、変更を受け付けられない理由を返す。
 */
export function ask({ title, messages = [], fields = [], actions = [["適用", "apply"]], check }) {
  return new Promise(resolve => {
    let result = null
    const changes = {}
    const dialog = create("dialog")
    dialog.setAttribute("aria-label", title)
    const form = create("form", { method: "dialog" }, create("strong", { textContent: title }))
    if (messages.length) form.append(create("div", { className: "messages" }, ...messages.map(textContent => create("p", { textContent }))))
    const list = create("div", { className: "fields" })
    for (const field of fields) addField(list, field, changes)
    form.append(list)
    const problem = create("p", { className: "invalid", hidden: true })
    problem.setAttribute("role", "alert")
    const buttons = actions.map(([textContent, value]) => create("button", { textContent, value }))
    form.append(problem, create("div", { className: "actions" }, create("button", { type: "button", textContent: "キャンセル", onclick: () => dialog.close() }), ...buttons))
    form.onsubmit = event => {
      event.preventDefault()
      problem.textContent = check?.(changes) ?? ""
      problem.hidden = !problem.textContent
      if (problem.textContent) return
      result = { action: event.submitter?.value || actions[0][1], changes }
      dialog.close()
    }
    dialog.append(form)
    dialog.onclose = () => {
      dialog.remove()
      resolve(result)
    }
    document.body.append(dialog)
    dialog.showModal()
    ;(form.querySelector("input,select") ?? buttons[0]).focus()
  })
}
