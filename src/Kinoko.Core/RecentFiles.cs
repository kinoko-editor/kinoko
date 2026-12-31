using System.Text.Json;

namespace Kinoko.Core;

/// <summary>最近開いたファイルの履歴。文書そのものには触れない。</summary>
public sealed class RecentFiles(string storePath)
{
    private const int MaxCount = 20;

    /// <summary>新しい順の一覧。履歴が壊れている場合は空として扱う。</summary>
    public IReadOnlyList<string> Load()
    {
        try
        {
            return File.Exists(storePath) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(storePath)) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public void Add(string path) => Save(Load().Where(p => !DocumentWorkflow.IsSamePath(p, path)).Prepend(Path.GetFullPath(path)));

    public void Remove(string path) => Save(Load().Where(p => !DocumentWorkflow.IsSamePath(p, path)));

    private void Save(IEnumerable<string> paths)
    {
        var json = JsonSerializer.Serialize(paths.Take(MaxCount).ToList());
        Directory.CreateDirectory(Path.GetDirectoryName(storePath)!);
        var temporary = $"{storePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, json);
            File.Move(temporary, storePath, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
