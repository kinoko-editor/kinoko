import { TaskItem } from "@tiptap/extension-list"

// 標準の処理は外側のチェック項目まで動かすため、カーソルに最も近い項目が別の種類ならその項目の処理に任せる。
function isInTaskItem({ $from }, name) {
  for (let depth = $from.depth; depth > 0; depth--) {
    const type = $from.node(depth).type.name
    if (type === name || type === "listItem") return type === name
  }
  return false
}

export const NestedTaskItem = TaskItem.extend({
  addKeyboardShortcuts() {
    const shortcuts = this.parent()
    const own = key => () => isInTaskItem(this.editor.state.selection, this.name) && shortcuts[key]()
    return { ...shortcuts, Tab: own("Tab"), "Shift-Tab": own("Shift-Tab") }
  }
}).configure({ nested: true })
