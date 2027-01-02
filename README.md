# kinoko
Kinoko Editor - キノコエディタ / A lightweight Markdown editor for Windows and Mac.

Windows 11とMac（Apple シリコン、macOS 15以降）で使えるMarkdown専用エディタです。Markdownを知らなくても、見たまま編集できます。

[公式サイト](https://kinoko-editor.github.io/)｜[ダウンロード](https://kinoko-editor.github.io/#download)｜[使い方](https://kinoko-editor.github.io/help.html)

![閲覧の画面。見出し、表、流れ図が整って表示されている](https://kinoko-editor.github.io/images/view.png)

## オフライン利用と通信

インターネットに接続していなくても、閲覧・編集・保存・図の表示・印刷・PDF出力を利用できます。

Kinoko Editor自身は、利用状況の収集や広告の表示を行いません。文書内の外部画像なども自動で取得しません。

ただし、Windows版が画面の表示に使用しているMicrosoft Edge WebView2は、インターネットに接続している場合、独自にMicrosoftへ通信することがあります。Microsoftは、WebView2の[必須の診断データ](https://learn.microsoft.com/microsoft-edge/webview2/concepts/data-privacy)の収集はアプリ側から停止できないと説明しています。Mac版は、macOSに含まれるWebKitを使用します。
