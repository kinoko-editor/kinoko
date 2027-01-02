import { Extension } from "@tiptap/core"
import { NodeSelection, TextSelection } from "@tiptap/pm/state"
import { CellSelection } from "@tiptap/pm/tables"
import { defaultBorder, rangeName, readPage, writeBlock, writeText } from "./kinoko-settings.js"
import {
  applyComment, buildTable, clear, contains, hiddenValues, insert, isSame, merge, overlaps, readGrid, remove, setStyle, settle, shorten, split, tablePart,
  width, withHeader
} from "./kinoko-table.js"
import { ask } from "./kinoko-dialogs.js"
import { replaceTable, selectedCells } from "./table-cells.js"
import { removeMarkers, textPlacement, textStyle } from "./kinoko-text.js"

const switches = [["指定なし", null], ["あり", true], ["なし", false]]
const styleFields = {
  color: { label: "文字の色", type: "color" },
  fill: { label: "背景の色", type: "color" },
  sizePt: { label: "文字の大きさ（6〜96pt）", type: "number", min: 6, max: 96 },
  bold: { label: "太字", type: "choice", options: switches },
  underline: { label: "下線", type: "choice", options: switches },
  align: { label: "横の位置", type: "choice", options: [["指定なし", null], ["左", "left"], ["中央", "center"], ["右", "right"]] },
  valign: { label: "縦の位置", type: "choice", options: [["指定なし", null], ["上", "top"], ["中央", "middle"], ["下", "bottom"]] }
}

function createFields(names, styles) {
  return names.map(name => {
    const values = styles.map(style => style?.[name] ?? null)
    return { ...styleFields[name], name, value: values[0], mixed: values.some(value => value !== values[0]) }
  })
}

function listHidden(values) {
  const shown = values.slice(0, 20).map(({ name, text }) => `${name}「${shorten(text)}」`)
  if (values.length > shown.length) shown.push(`ほか ${values.length - shown.length} 件`)
  return shown.join("\n")
}

/**
 * 専用の書式の操作。hostは編集画面との窓口で、notify、text（文書の原文）、page、setPage、parseを持つ。
 * 画面を開いている間に文書が替わった場合は、何も変えない。
 */
export function createCommands(editor, host) {
  const confirm = async options => {
    const { doc } = editor.state
    const result = await ask(options)
    return editor.state.doc === doc ? result : null
  }
  const createId = () => {
    const text = host.text()
    let number = 1
    while (text.includes(`"table-${number}"`)) number++
    return `table-${number}`
  }

  // 選んでいるセルの範囲と、表の格子。表の外ではnullを返す。
  function readArea() {
    const { state } = editor
    const area = selectedCells(state)
    if (!area) return null
    const original = readGrid(area.table)
    const grid = withHeader(original)
    const shift = grid === original ? 0 : 1
    return {
      ...area, grid, isRange: state.selection instanceof CellSelection,
      range: { top: area.top + shift, left: area.left, bottom: area.bottom - 1 + shift, right: area.right - 1 }
    }
  }

  function apply({ table, tableStart, isRange }, grid, range) {
    const next = buildTable(settle(grid, createId))
    const top = Math.min(range.top, grid.rows.length - 1)
    const left = Math.min(range.left, width(grid) - 1)
    const end = [Math.min(range.bottom, grid.rows.length - 1), Math.min(range.right, width(grid) - 1)]
    editor.view.dispatch(replaceTable(editor.state.tr, tableStart - 1, table, next, [top, left], isRange ? end : null).scrollIntoView())
  }

  function needArea() {
    const area = readArea()
    if (!area) host.notify("表のセルにカーソルを置くか、セルを選んでください。")
    return area
  }

  async function cellStyle() {
    const area = needArea()
    if (!area) return
    const { grid, range } = area
    const styles = grid.rows.flatMap((row, r) => row.cells.flatMap((cell, c) => {
      const isHidden = grid.merges.some(item => overlaps(item, { top: r, left: c, bottom: r, right: c }) && (item.top !== r || item.left !== c))
      return contains(range, { top: r, left: c, bottom: r, right: c }) && !isHidden ? [cell.style] : []
    }))
    const result = await confirm({
      title: "セルの書式",
      messages: range.top === 0 ? ["見出しの行には、行全体で同じ書式を使います。"] : [],
      fields: createFields(["fill", "color", "bold", "underline", "sizePt", "align", "valign"], styles)
    })
    if (result && Object.keys(result.changes).length) apply(area, setStyle(grid, range, result.changes), range)
  }

  async function tableStyle() {
    const area = needArea()
    if (!area) return
    const { grid, range } = area
    const columns = width(grid)
    const border = { ...defaultBorder, ...grid.border, style: grid.border ? grid.border.style ?? "solid" : null }
    const first = Math.max(1, range.top)
    const heights = grid.rows.slice(first, range.bottom + 1).map(row => row.height)
    const readWidths = text => text === null ? null : text.split(/[,、\s]+/).filter(Boolean).map(Number)
    const result = await confirm({
      title: "表の列幅・行高・罫線",
      fields: [
        { name: "widths", label: `列幅（%、左から${columns}列分を「,」で区切り、合計100）`, type: "text", value: grid.widths?.join(",") ?? "", hint: "自動" },
        ...heights.length ? [{ name: "height", label: "選んだ行の最小の高さ（px）", type: "number", min: 1, max: 10000,
          value: heights[0], mixed: heights.some(height => height !== heights[0]), hint: "自動" }] : [],
        { name: "style", label: "罫線の種類", type: "choice", value: border.style,
          options: [["標準", null], ["実線", "solid"], ["破線", "dashed"], ["点線", "dotted"], ["なし", "none"]] },
        { name: "widthPx", label: "罫線の太さ（1〜8px）", type: "number", min: 1, max: 8, value: border.widthPx },
        { name: "color", label: "罫線の色", type: "color", value: border.color }
      ],
      check({ widths = null }) {
        const values = readWidths(widths)
        const isValid = !values || values.length === columns && values.every(value => Number.isInteger(value) && value > 0) &&
          values.reduce((sum, value) => sum + value, 0) === 100
        return isValid ? "" : `列幅は、${columns}列分の1以上の整数で、合計を100にしてください。`
      }
    })
    if (!result) return
    const { widths, height, ...line } = result.changes
    const next = { ...grid, rows: [...grid.rows] }
    if (widths !== undefined) next.widths = readWidths(widths)
    if (height !== undefined) for (let r = first; r <= range.bottom; r++) next.rows[r] = { ...next.rows[r], height }
    if (Object.keys(line).length) {
      // 太さや色だけを変えた場合は、実線として設定する。
      const style = line.style === undefined ? border.style ?? "solid" : line.style
      next.border = style && { style, widthPx: line.widthPx ?? border.widthPx, color: line.color ?? border.color }
    }
    if (Object.keys(result.changes).length) apply(area, next, range)
  }

  async function mergeCells() {
    const area = needArea()
    if (!area) return
    const { grid, range } = area
    if (range.top === range.bottom && range.left === range.right || grid.merges.some(item => contains(item, range))) {
      host.notify("結合するセルを、ドラッグして2つ以上選んでください。")
      return
    }
    if (range.top === 0) {
      host.notify("見出しの行は結合できません。データの行だけを選んでください。")
      return
    }
    if (grid.merges.some(item => overlaps(item, range) && !contains(range, item))) {
      host.notify("選んだ範囲が、ほかの結合と一部だけ重なっています。結合したセルの全体を含めて選んでください。")
      return
    }
    const hidden = hiddenValues(grid, range)
    if (hidden.length && !await confirm({
      title: "セルを結合しますか？",
      messages: [`次の${hidden.length}件の値は、結合している間は表示されません。値は文書に残り、結合を解除すると元に戻ります。`, listHidden(hidden)],
      actions: [["結合する", "merge"]]
    })) return
    apply({ ...area, isRange: false }, merge(grid, range), range)
  }

  function splitCells() {
    const area = needArea()
    if (!area) return
    const { grid, range } = area
    if (grid.merges.some(item => overlaps(item, range))) apply(area, split(grid, range), range)
    else host.notify("結合したセルを選んでください。")
  }

  async function addLine(axis) {
    const area = readArea()
    const { grid, range } = area
    const [start, end] = axis === "row" ? ["top", "bottom"] : ["left", "right"]
    const index = range[end] + 1
    const name = axis === "row" ? "行" : "列"
    const wide = grid.merges.filter(item => item[start] < index && item[end] >= index)
    if (wide.length && !await confirm({
      title: `結合した範囲の途中に${name}を追加しますか？`,
      messages: [`${wide.map(merge => rangeName({ ...merge, top: merge.top - 1, bottom: merge.bottom - 1 })).join("、")}の結合を広げ、追加した${name}も含めます。`],
      actions: [["追加する", "add"]]
    })) return
    apply({ ...area, isRange: false }, insert(grid, axis, index, range[end]), range)
  }

  async function removeLine(axis) {
    const area = readArea()
    const { grid, range, tableStart, table } = area
    const [start, end] = axis === "row" ? ["top", "bottom"] : ["left", "right"]
    const name = axis === "row" ? "行" : "列"
    const size = axis === "row" ? grid.rows.length : width(grid)
    if (range[start] === 0 && range[end] === size - 1) {
      editor.view.dispatch(editor.state.tr.delete(tableStart - 1, tableStart - 1 + table.nodeSize))
      return
    }
    if (axis === "row" && range.top === 0) {
      host.notify("書式を設定した表では、見出しの行を削除できません。")
      return
    }
    const removed = axis === "row" ? { ...range, left: 0, right: width(grid) - 1 } : { ...range, top: 0, bottom: grid.rows.length - 1 }
    const touched = grid.merges.filter(item => overlaps(item, removed))
    const names = new Set(grid.rows.flatMap((row, r) => row.cells.flatMap((_, c) =>
      contains(removed, { top: r, left: c, bottom: r, right: c }) ? [rangeName({ top: r - 1, left: c, bottom: r - 1, right: c })] : [])))
    const hidden = touched.flatMap(item => hiddenValues(grid, item)).filter(item => names.has(item.name))
    if (touched.some(item => !contains(removed, item)) || hidden.length) {
      const messages = [`${touched.map(merge => rangeName({ ...merge, top: merge.top - 1, bottom: merge.bottom - 1 })).join("、")}の結合が変わります。`]
      if (hidden.length) messages.push("次の隠れている値も削除します。", listHidden(hidden))
      if (!await confirm({ title: `結合したセルを含む${name}を削除しますか？`, messages, actions: [["削除する", "remove"]] })) return
    }
    apply({ ...area, isRange: false }, remove(grid, axis, range[start], range[end]), range)
  }

  async function restoreTable() {
    const { selection } = editor.state
    if (selection instanceof NodeSelection && selection.node.type.name === "protectedBlock") return restoreBlock(selection)
    const area = readArea()
    if (!area?.grid.id) {
      host.notify("書式を設定した表か、保護中の部分を選んでください。")
      return
    }
    const hidden = area.grid.merges.flatMap(item => hiddenValues(area.grid, item))
    const result = await confirm({
      title: "この表の書式をすべて外しますか？",
      messages: ["セルの値は変わりません。", ...hidden.length ? ["結合で隠れている次の値が表示されます。", listHidden(hidden)] : []],
      actions: [["書式を外す", "clear"]]
    })
    if (result) apply(area, clear(area.grid), area.range)
  }

  // 保護中の部分を、書式を確かめたうえで編集できる形に戻す。
  async function restoreBlock({ node, from }) {
    const { raw, reason } = node.attrs
    const replace = (...nodes) => {
      const { tr, doc, schema } = editor.state
      const next = nodes.length || doc.childCount > 1 ? nodes : [schema.nodes.paragraph.create()]
      editor.view.dispatch(tr.replaceWith(from, from + node.nodeSize, next).setMeta("kinoko", true).scrollIntoView())
    }
    if (!reason || !/^(?:(?!-->)[\s\S])*-->/.test(raw)) {
      host.notify("この部分は、ソース編集で修正してください。")
      return
    }
    const isComment = /^ {0,3}<!--/.test(raw)
    const text = tablePart(raw)
    if (isComment && !/kinoko-text\b/.test(text)) {
      if (await confirm({ title: "使われていない設定を削除しますか？", messages: [reason, "削除するのは、設定のコメントだけです。"], actions: [["削除する", "remove"]] })) replace()
      return
    }
    const isTable = raw.length > text.length
    const plain = host.parse(isTable ? text : removeMarkers(raw))
    if (!plain) {
      host.notify("リッチ編集で扱えない記述があるため、ソース編集で修正してください。")
      return
    }
    let grid = null
    if (isTable) {
      try {
        ({ grid } = applyComment(plain, text, raw.slice(text.length).trim(), false))
      } catch {
        // 読み取れない設定は再適用できないため、外す操作だけを示す。
      }
    }
    const messages = [reason]
    if (grid) {
      const merges = grid.merges.map(item => rangeName({ ...item, top: item.top - 1, bottom: item.bottom - 1 }))
      messages.push(merges.length ? `再適用すると、今の表の${merges.join("、")}を結合し、ほかの書式も同じ番地に付けます。` : "再適用すると、今の表の同じ番地に書式を付けます。")
      const hidden = grid.merges.flatMap(item => hiddenValues(grid, item))
      if (hidden.length) messages.push("結合で次の値が隠れます。値は文書に残ります。", listHidden(hidden))
    }
    const result = await confirm({
      title: grid ? "書式を再適用しますか？" : "書式を外しますか？",
      messages,
      actions: [...grid ? [["再適用する", "apply"]] : [], ["書式を外す", "clear"]]
    })
    if (!result) return
    if (result.action === "clear") return replace(plain)
    const isRepeated = [...host.text().matchAll(/"id"\s*:\s*"([^"]*)"/g)].filter(match => match[1] === grid.id).length > 1
    replace(buildTable(isRepeated ? { ...grid, id: createId(), comment: null } : grid))
  }

  // 書式を付けられる範囲を調べ、文字ごとの位置と今の書式を返す。
  function readTexts() {
    const { state } = editor
    let { from, to, $from } = state.selection
    const type = state.schema.marks.kinokoText
    if (!(state.selection instanceof TextSelection) || $from.depth !== 1 || $from.parent.type.name !== "paragraph" || !$from.sameParent(state.selection.$to)) {
      host.notify(textPlacement + "1つの段落の中で、文字を選んでください。表ではセルの書式を使えます。")
      return null
    }
    if (from === to) {
      editor.commands.extendMarkRange("kinokoText")
      ;({ from, to } = editor.state.selection)
    }
    const text = state.doc.textBetween(from, to, "\n", "\uFFFC")
    from += text.length - text.trimStart().length
    to -= text.length - text.trimEnd().length
    if (from >= to) {
      host.notify("書式を付ける文字を選んでください。")
      return null
    }
    const parts = []
    let problem = /\n|\uFFFC/.test(text.trim()) ? "改行や画像を含む範囲には使えません。1行の中で文字を選んでください。" : ""
    // 住所の形の文字は、閲覧でリンクになる。
    if (/https?:|ftp:|mailto:|www\./i.test(text)) problem = "リンクになる文字には使えません。"
    state.doc.nodesBetween(from, to, (node, position) => {
      if (!node.isText) return
      const mark = type.isInSet(node.marks)
      if (node.marks.length > (mark ? 1 : 0)) problem = "太字やリンクなどを付けた文字には使えません。先に、その装飾を外してください。"
      parts.push({ from: Math.max(from, position), to: Math.min(to, position + node.nodeSize), mark, style: mark ? textStyle(mark) : {} })
    })
    if (problem) host.notify(problem)
    return problem ? null : { from, to, parts, type }
  }

  function applyText({ from, to, parts, type }, changes) {
    const { tr } = editor.state
    for (const part of parts) {
      const style = { ...part.style, ...changes }
      const next = Object.fromEntries(["color", "fill", "sizePt", "underline", "bold"].flatMap(key => (style[key] ?? null) !== null ? [[key, style[key]]] : []))
      if (isSame(next, part.style)) continue
      tr.removeMark(part.from, part.to, type)
      if (Object.keys(next).length) tr.addMark(part.from, part.to, type.create({ comment: writeText(next) }))
    }
    editor.view.dispatch(tr.setSelection(TextSelection.create(tr.doc, from, to)))
  }

  async function styleText() {
    const range = readTexts()
    if (!range) return
    const result = await confirm({ title: "文字の書式", fields: createFields(["color", "fill", "sizePt", "bold", "underline"], range.parts.map(part => part.style)) })
    if (result && Object.keys(result.changes).length) applyText(range, result.changes)
  }

  async function pageSetup() {
    const page = host.page()
    if (page === undefined) return
    const standard = page ?? { paper: null, orientation: "portrait", marginMm: [16, 16, 16, 16] }
    const sides = ["上", "右", "下", "左"]
    const create = changes => {
      const paper = changes.paper === undefined ? standard.paper : changes.paper
      // 向きや余白だけを変えた場合は、A4として設定する。
      if (!paper && (changes.paper === null || !Object.keys(changes).length)) return null
      return {
        paper: paper ?? "A4", orientation: changes.orientation ?? standard.orientation,
        marginMm: sides.map((_, i) => changes[`margin${i}`] === undefined ? standard.marginMm[i] : changes[`margin${i}`] ?? 0)
      }
    }
    const result = await confirm({
      title: "ページ設定",
      messages: ["印刷とPDFに使う用紙を、この文書に保存します。"],
      fields: [
        { name: "paper", label: "用紙", type: "choice", value: standard.paper, options: [["指定しない（A4・余白16mm）", null], ["A4", "A4"], ["A3", "A3"]] },
        { name: "orientation", label: "向き", type: "choice", value: standard.orientation, options: [["縦", "portrait"], ["横", "landscape"]] },
        ...sides.map((side, i) => ({ name: `margin${i}`, label: `${side}の余白（mm）`, type: "number", min: 0, max: 400, value: standard.marginMm[i] }))
      ],
      check(changes) {
        const next = create(changes)
        try {
          if (next) readPage(JSON.stringify({ v: 1, page: next }))
          return ""
        } catch {
          return "余白が大きすぎて、印刷できる範囲がありません。"
        }
      }
    })
    if (!result || !Object.keys(result.changes).length) return
    const next = create(result.changes)
    host.setPage(next, next ? writeBlock("kinoko-document", { v: 1, page: next }) : "")
  }

  const commands = { cellStyle, tableStyle, mergeCells, splitCells, restoreTable, textStyle: styleText, pageSetup }
  const lines = {
    table: () => addLine("row"), column: () => addLine("column"), removeRow: () => removeLine("row"), removeColumn: () => removeLine("column")
  }
  const isStyled = () => !!selectedCells(editor.state)?.table.attrs.kinoko

  return {
    createId,
    /** 専用の書式に関わる操作であれば行い、trueを返す。標準の操作に任せる場合はfalseを返す。 */
    run(action, isKinoko) {
      if (Object.hasOwn(commands, action)) {
        if (isKinoko) commands[action]()
        else host.notify("この書式は、Kinoko Markdown（.knmd）の文書で使えます。「名前を付けて保存」で種類を変えられます。")
        return true
      }
      if (Object.hasOwn(lines, action) && isStyled()) {
        lines[action]()
        return true
      }
      const { from, to } = editor.state.selection
      if (!/^(?:bold|italic|strike|code)$/.test(action) || !editor.state.doc.rangeHasMark(from, to, editor.schema.marks.kinokoText)) return false
      if (action === "bold") {
        const range = readTexts()
        if (range) applyText(range, { bold: range.parts.every(part => part.style.bold) ? null : true })
      } else host.notify("書式を付けた文字には、ほかの装飾を重ねられません。")
      return true
    },
    isStyled,
    addRow: () => addLine("row")
  }
}

/** 書式のある表では、最後のセルでTabを押したときも、書式と列幅を引き継いで行を増やす。 */
export const StyledTableKeys = Extension.create({
  name: "styledTableKeys",
  priority: 1000,
  addOptions: () => ({ commands: () => null }),
  addKeyboardShortcuts() {
    return {
      Tab: () => {
        const commands = this.options.commands()
        if (!commands?.isStyled()) return false
        if (this.editor.commands.goToNextCell()) return true
        commands.addRow()
        return this.editor.commands.goToNextCell() || true
      },
      "Mod-b": () => this.options.commands()?.run("bold", true) ?? false
    }
  }
})
