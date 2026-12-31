namespace Kinoko.Core;

/// <summary>次回の起動に引き継ぐ設定。</summary>
public sealed record AppSettings
{
    public bool Dark { get; init; }
}

/// <summary>設定の保存先。読めない場合は初期設定で続ける。</summary>
public sealed class SettingsFile(string storePath)
{
    public AppSettings Load()
    {
        try
        {
            return JsonFile.Read<AppSettings>(storePath) ?? new();
        }
        catch (Exception error) when (DocumentWorkflow.IsFileError(error))
        {
            System.Diagnostics.Trace.TraceWarning("設定を読めません: " + error.GetType().Name);
            return new();
        }
    }

    public void Save(AppSettings settings) => JsonFile.Write(storePath, settings);
}
