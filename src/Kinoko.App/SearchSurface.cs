using System.Text.Json;
using Kinoko.Core;

namespace Kinoko.App;

/// <summary>画面から読み取った検索対象と、検索を始める位置。</summary>
internal sealed record SearchContent(Guid? Id, List<SearchSegment> Segments, int OriginSegment, int OriginOffset);

internal sealed record SearchRange(int Segment, int Start, int Length);

internal sealed record SearchEdit(int Segment, int Start, int Length, string Text);

/// <summary>検索と目次の操作を受け付ける本文の画面。</summary>
internal interface ISearchSurface
{
    Task<SearchContent?> ReadSearchAsync();

    /// <returns>読み取り後に本文が変わっていた場合はfalse。</returns>
    Task<bool> MarkSearchAsync(IReadOnlyList<SearchRange> ranges, int index, bool scroll);

    /// <summary>強調を解除し、現在の一致を選択して本文へ戻る。</summary>
    Task LeaveSearchAsync(SearchRange? range);

    Task GoToLineAsync(int line);
}

internal static class SearchJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    public static string Write(object? value) => JsonSerializer.Serialize(value, Options);
    public static T? Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}
