namespace Kinoko.Core;

/// <summary>
/// 最近開いたファイルの履歴。文書そのものには触れない。
/// 履歴がまだない間だけ以前の保存先から読み、次の更新で新しい保存先に書く。以前の履歴は変えない。
/// </summary>
public sealed class RecentFiles(string storePath, string? previousPath = null)
{
    private const int MaxCount = 20;

    /// <summary>新しい順の一覧。履歴が壊れている場合は空として扱う。</summary>
    public IReadOnlyList<string> Load()
    {
        if (previousPath is null || File.Exists(storePath)) return JsonFile.Read<List<string>>(storePath) ?? [];
        try
        {
            return JsonFile.Read<List<string>>(previousPath) ?? [];
        }
        catch (Exception error) when (DocumentWorkflow.IsFileError(error))
        {
            // 以前の履歴を読めなくても、新しい履歴は記録できるようにする。
            return [];
        }
    }

    public void Add(string path) => Save(Load().Where(p => !DocumentWorkflow.IsSamePath(p, path)).Prepend(Path.GetFullPath(path)));

    public void Remove(string path) => Save(Load().Where(p => !DocumentWorkflow.IsSamePath(p, path)));

    private void Save(IEnumerable<string> paths) => JsonFile.Write(storePath, paths.Take(MaxCount).ToList());
}
