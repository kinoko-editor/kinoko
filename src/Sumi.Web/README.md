# Sumi.Web

ソース編集と履歴にはCodeMirror 6、リッチ編集にはTiptapを使用します。rich.jsは変更したブロックだけを変換し、未編集ブロックの原文を維持します。ビルドにはNode.js 24とnpmを使います。

Sumi.Appのビルド時にnpm ciで固定版を復元し、build.mjsで生成したJavaScriptを本体に埋め込みます。配布時は出力先のSourceEditor-NOTICE.txtを同梱してください。

このディレクトリで原文と改行の復元を確認できます。

```powershell
npm ci --ignore-scripts
npm test
npm run build
```
