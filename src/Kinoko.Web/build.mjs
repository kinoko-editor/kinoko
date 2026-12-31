import { build } from "esbuild"
import { existsSync, readFileSync, writeFileSync } from "node:fs"
import { dirname, join } from "node:path"

const result = await build({
  entryPoints: ["source.js"],
  bundle: true,
  minify: true,
  platform: "browser",
  outfile: "dist/source.js",
  metafile: true
})

// 図と色分けは必要な文書だけで読み込むため、編集画面とは別のファイルにする。
const extras = await build({
  entryPoints: ["diagram.js", "code-colors.js"],
  bundle: true,
  minify: true,
  platform: "browser",
  outdir: "dist",
  metafile: true
})

const notices = new Map()
for (const input of Object.keys({ ...result.metafile.inputs, ...extras.metafile.inputs })) {
  if (!input.startsWith("node_modules/")) continue
  let folder = dirname(input)
  while (folder !== "." && !notices.has(folder)) {
    const license = ["LICENSE", "LICENSE.md", "LICENSE.txt"].map(name => join(folder, name))
      .find(path => {
        try { return readFileSync(path, "utf8").length > 0 }
        catch (error) { if (error.code !== "ENOENT") throw error }
      })
    if (license) {
      const others = join(folder, "THIRD_PARTY_NOTICES")
      notices.set(folder, readFileSync(license, "utf8") + (existsSync(others) ? "\n" + readFileSync(others, "utf8") : ""))
      break
    }
    folder = dirname(folder)
  }
  if (folder === ".") throw new Error("License missing: " + input)
}
writeFileSync("dist/NOTICE.txt", Array.from(notices, ([folder, license]) =>
  folder.slice("node_modules/".length) + "\n" + license).join("\n\n"))
