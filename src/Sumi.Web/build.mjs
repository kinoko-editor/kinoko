import { build } from "esbuild"
import { readFileSync, writeFileSync } from "node:fs"
import { dirname, join } from "node:path"

const result = await build({
  entryPoints: ["source.js"],
  bundle: true,
  platform: "browser",
  outfile: "dist/source.js",
  metafile: true
})

const notices = new Map()
for (const input of Object.keys(result.metafile.inputs)) {
  if (!input.startsWith("node_modules/")) continue
  let folder = dirname(input)
  while (folder !== "." && !notices.has(folder)) {
    const license = ["LICENSE", "LICENSE.md", "LICENSE.txt"].map(name => join(folder, name))
      .find(path => {
        try { return readFileSync(path, "utf8").length > 0 }
        catch (error) { if (error.code !== "ENOENT") throw error }
      })
    if (license) {
      notices.set(folder, readFileSync(license, "utf8"))
      break
    }
    folder = dirname(folder)
  }
  if (folder === ".") throw new Error("License missing: " + input)
}
writeFileSync("dist/NOTICE.txt", Array.from(notices, ([folder, license]) =>
  folder.slice("node_modules/".length) + "\n" + license).join("\n\n"))
