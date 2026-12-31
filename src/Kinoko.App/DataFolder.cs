using System.IO;

namespace Kinoko.App;

/// <summary>アプリが使うデータの保存先。文書そのものは保存しない。</summary>
internal static class DataFolder
{
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string Current { get; } = Path.Combine(Local, "KinokoEditor");

    /// <summary>0.2.0までの保存先。履歴と復元データの読み取りだけに使い、新しいデータは書かない。</summary>
    public static string Previous { get; } = Path.Combine(Local, "Sumi");
}
