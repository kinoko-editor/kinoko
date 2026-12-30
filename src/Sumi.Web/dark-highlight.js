import { HighlightStyle, syntaxHighlighting } from "@codemirror/language"
import { tags as t } from "@lezer/highlight"

// 標準の配色は明るい背景向けで、暗い背景では記号が読めないため、ダーク配色用の色を定める。
export const darkHighlight = syntaxHighlighting(HighlightStyle.define([
  { tag: t.meta, color: "#b5c7cb" },
  { tag: t.link, textDecoration: "underline" },
  { tag: t.heading, textDecoration: "underline", fontWeight: "bold" },
  { tag: t.emphasis, fontStyle: "italic" },
  { tag: t.strong, fontWeight: "bold" },
  { tag: t.strikethrough, textDecoration: "line-through" },
  { tag: t.keyword, color: "#e3a6ef" },
  { tag: [t.atom, t.bool, t.url, t.contentSeparator, t.labelName, t.definition(t.variableName), t.definition(t.propertyName)], color: "#9cc4ff" },
  { tag: [t.literal, t.inserted, t.string], color: "#9bdba0" },
  { tag: [t.regexp, t.escape, t.special(t.string)], color: "#f3b27a" },
  { tag: [t.typeName, t.namespace, t.className, t.macroName, t.special(t.variableName)], color: "#f0d08a" },
  { tag: t.comment, color: "#a3b1b6" },
  { tag: [t.deleted, t.invalid], color: "#ffabab" }
]))
