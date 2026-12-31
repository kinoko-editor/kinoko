using System.IO;
using Microsoft.Web.WebView2.Core;

namespace Kinoko.App;

/// <summary>
/// WebView2が使う一時データの保存先。文書の内容は保存しない。
/// 全画面で同じ場所を使い、ブラウザーの共通プロセスを1組にまとめてメモリを抑える。
/// </summary>
internal static class WebData
{
    /// <summary>性能測定で新規環境を再現するときだけ、別の場所に変更する。</summary>
    internal static string Root { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SumiEditor");

    public static string Folder => Path.Combine(Root, "Web");

    /// <summary>
    /// 画面はすべてアプリ内のデータで表示するため、名前解決を止めて外部との通信を防ぐ。
    /// 異常終了時の記録には文書の内容が含まれ得るため、Microsoftへ自動送信させない。
    /// WebView2自体が送る必須の診断データは、アプリからは止められない。
    /// 同じ保存先を使う画面では、起動設定を揃える必要がある。
    /// </summary>
    public static Task<CoreWebView2Environment> CreateEnvironmentAsync() =>
        CoreWebView2Environment.CreateAsync(null, Folder, new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = "--host-resolver-rules=\"MAP * ~NOTFOUND\" --disable-background-networking --disable-component-update --disable-domain-reliability",
            IsCustomCrashReportingEnabled = true
        });

    /// <summary>実行環境がない場合は必要なものを案内する。自動では取得しない。</summary>
    public static string Describe(Exception exception) => exception is WebView2RuntimeNotFoundException
        ? "文書の表示と編集には、Microsoft Edge WebView2 ランタイムが必要です。\n\n" +
          "このPCでは見つかりませんでした。Microsoftの公式サイトから「WebView2 ランタイム」を入手してインストールし、Kinoko Editorを起動し直してください。"
        : exception.Message;
}
