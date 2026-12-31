using System.Text.Json;

namespace Kinoko.Core;

/// <summary>履歴や設定の保存に使うJSONファイル。書込中に止まっても、前の内容を壊さない。</summary>
internal static class JsonFile
{
    /// <summary>ファイルがない場合や、内容が壊れている場合はnullを返す。</summary>
    public static T? Read<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static void Write<T>(string path, T value)
    {
        var json = JsonSerializer.Serialize(value);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, json);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
