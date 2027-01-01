namespace Kinoko.Mac;

/// <summary>設定と履歴の保存先。文書そのものは保存しない。</summary>
internal static class DataFolder
{
    /// <summary>~/Library/Application Support/KinokoEditor。検証では、起動前に別の場所へ替える。</summary>
    public static string Current { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KinokoEditor");
}
