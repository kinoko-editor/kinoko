using System.Text.Json;
using System.Text.RegularExpressions;
using Kinoko.Core;
using Xunit;

namespace Kinoko.Markdown.Tests;

public class KinokoTests
{
    private static readonly string Sample = Read("sample.knmd"), Standard = Read("sample.md");
    private static readonly KinokoMarkup Markup = new();

    private static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", name));
    private static string Render(string source, PrintLayout? print = null) =>
        Regex.Match(MarkdownPreview.Render(source, print: print, format: DocumentFormat.Kinoko), "<body>(.*)</body>", RegexOptions.Singleline).Groups[1].Value;

    private static string WithTable(string table, string settings) =>
        $"{table}\n\n<!-- kinoko-table\n{{\"v\":1,\"id\":\"t\",\"sourceSha256\":\"{KinokoDocument.GetHash(table)}\"{(settings.Length > 0 ? "," + settings : "")}}}\n-->\n";

    public static TheoryData<string, string, string?> SettingCases()
    {
        var data = new TheoryData<string, string, string?>();
        foreach (var item in JsonDocument.Parse(Read("settings.json")).RootElement.EnumerateArray())
            data.Add(item.GetProperty("kind").GetString()!, item.GetProperty("json").GetString()!, item.GetProperty("error").GetString());
        return data;
    }

    // 同じ例を編集画面のテストでも使い、OSや画面によって判断が分かれないことを確かめる。
    [Theory]
    [MemberData(nameof(SettingCases))]
    public void ChecksSettings(string kind, string json, string? error)
    {
        json = json.Replace("$", new string('0', 64));
        Action read = kind switch
        {
            "table" => () => KinokoSettings.ReadTable(json, 3, 4),
            "text" => () => KinokoSettings.ReadText(json),
            _ => () => KinokoSettings.ReadPage(json)
        };
        if (error is null) read();
        else Assert.Equal(error, Assert.Throws<KinokoSettingException>(read).Message);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ShowsSampleWithMergesAndStyles(string lineBreak)
    {
        var html = Render(Sample.ReplaceLineEndings(lineBreak));
        Assert.Equal(2, Regex.Count(html, "rowspan=\"2\""));
        Assert.Equal(1, Regex.Count(html, ">基本情報</td>"));
        Assert.Equal(1, Regex.Count(html, ">連絡先</td>"));
        Assert.Contains("A2「基本情報」", html);
        Assert.Contains("<col style=\"width:18%\">", html);
        Assert.Contains("--cell-border:1px solid #78918B", html);
        Assert.Contains("<tr style=\"height:36px\">", html);
        Assert.Contains("<span style=\"color:#A02924;text-decoration:underline;font-size:12pt\">○</span>", html);
        Assert.Contains("<th style=\"background:#174D46;color:#FFFFFF;text-align:center\">必須</th>", html);
        Assert.DoesNotContain("kinoko-", html);
        Assert.DoesNotContain("problem", html);
        // 結合した行でも、2列目の項目名が先頭の列へずれない。
        Assert.Matches("<tr style=\"height:36px\">\\s*<td>氏名</td>", html);
        Assert.Equal(["A4", "True", "15,18,15,18"], MarkdownPreview.GetPage(Sample, DocumentFormat.Kinoko) is { } page
            ? [page.Paper, page.Landscape.ToString(), string.Join(",", page.MarginMm)] : []);
    }

    [Fact]
    public void PrintDoesNotRevealHiddenValuesOrProblems()
    {
        var html = Render(Sample + "\n<!-- kinoko-table\n{}\n-->\n", new(true, true));
        Assert.DoesNotContain("title=", html);
        Assert.DoesNotContain("problem", html);
        Assert.Contains("rowspan=\"2\"", html);
    }

    [Fact]
    public void OrdinaryMarkdownIgnoresSettings()
    {
        Assert.DoesNotContain("rowspan", MarkdownPreview.Render(Sample));
        Assert.Null(MarkdownPreview.GetPage(Sample, DocumentFormat.Markdown));
        // 専用の書式を使わない文書は、どちらの形式でも同じに見える。
        Assert.Equal(MarkdownPreview.Render(Standard), MarkdownPreview.Render(Standard, format: DocumentFormat.Kinoko));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ExportsSampleAsStandardMarkdown(string lineBreak)
    {
        var export = Markup.Export(Sample.ReplaceLineEndings(lineBreak));
        Assert.Equal(Standard.ReplaceLineEndings(lineBreak), export.Text);
        Assert.Contains("表1件の結合2か所を解除します。", export.Summary);
        Assert.Contains("非表示だったA2の「基本情報」、A4の「連絡先」が表示されます。", export.Summary);
        Assert.Contains("列幅、行高、セルの書式、罫線、文字の書式1か所、ページ設定は引き継がれません。", export.Summary);
    }

    [Fact]
    public void ExportKeepsUnrelatedText()
    {
        const string text = """
            # 見出し

            <!-- 一般のコメント kinoko-table -->

            `<!-- kinoko-text {"v":1,"bold":true} -->`と<b>生のHTML</b>

            ```
            <!-- kinoko-table
            {"v":9}
            -->
            ```

            > <!-- kinoko-text {"v":1} -->引用<!-- /kinoko-text -->

            <div>
            <!-- kinoko-text {"v":1,"bold":true} -->例<!-- /kinoko-text -->
            </div>

            前<!-- kinoko-text {"v":1,"bold":true} -->太い<!-- /kinoko-text -->後
            """;
        var export = Markup.Export(text);
        Assert.Empty(export.Problems);
        Assert.Equal(text.Replace("前<!-- kinoko-text {\"v\":1,\"bold\":true} -->太い<!-- /kinoko-text -->後", "前太い後"), export.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("# 題\n")]
    public void ExportAllowsBlankLinesAfterDocumentSetting(string text) =>
        Assert.Equal("\n\n" + text, Markup.Export("<!-- kinoko-document\n{\"v\":1}\n-->\n\n\n\n" + text).Text);

    [Fact]
    public void ExportKeepsTableApartFromFollowingText()
    {
        var text = WithTable("| a | b |\n| --- | --- |\n| 1 | 2 |", "") + "続き\n";
        Assert.Equal("| a | b |\n| --- | --- |\n| 1 | 2 |\n\n続き\n", Markup.Export(text).Text);
    }

    [Theory]
    [InlineData("| 基本情報 | 氏名 |", "| 基本情報 | 名前 |", "27行目：表の内容が、書式を設定した後に変わっています。")]
    [InlineData("  \"v\": 1,\n  \"id\"", "  \"v\": 2,\n  \"id\"", "対応していない版（v）の設定です。")]
    [InlineData("○<!-- /kinoko-text -->", "○", "文字の書式の終了がありません。")]
    [InlineData("\"border\"", "\"borders\"", "対応していない設定「borders」があります。")]
    [InlineData("]\n}\n-->\n\n## 登録時", "]\n}\n\n## 登録時", "kinoko-tableのコメントが閉じていません。")]
    public void UnreadableSettingStopsExportAndShowsReason(string before, string after, string reason)
    {
        var text = Sample.Replace(before, after);
        Assert.NotEqual(Sample, text);
        var export = Markup.Export(text);
        Assert.Null(export.Text);
        Assert.Contains(export.Problems, problem => problem.Contains(reason.Split('：')[^1]));
        var html = Render(text);
        Assert.Contains("class=\"problem\"", html);
        // 表の書式を適用しないときは、隠れていた値も含めてすべて表示する。
        if (!reason.Contains("文字")) Assert.Equal(2, Regex.Count(html, ">基本情報</td>"));
        else Assert.Equal(1, Regex.Count(html, ">基本情報</td>"));
    }

    [Fact]
    public void ProblemDoesNotAffectOtherTables()
    {
        var first = WithTable("| a | b |\n|---|---|\n| 1 | 2 |", "\"merge\":[\"A1:B1\"]");
        var html = Render(first + "\n" + first.Replace("\"t\"", "\"u\"").Replace("| 1 |", "| 9 |"));
        Assert.Equal(1, Regex.Count(html, "colspan=\"2\""));
        Assert.Contains("<td>9</td>", html);
        // 同じ名前の表は、どちらが対象か決められないため両方とも保留する。
        Assert.DoesNotContain("colspan", Render(first + "\n" + first));
    }

    [Theory]
    [InlineData("| a | b |\n|---|---|\n| 1 |", "列の数がそろっていない行があります。")]
    [InlineData("| a | b |\n|---|---|\n| 1 | 2 | 3 |", "列の数がそろっていない行があります。")]
    public void HoldsTableWithUnevenColumns(string table, string reason) =>
        Assert.Contains(reason, Assert.Single(Markup.Export(WithTable(table, "")).Problems));

    [Fact]
    public void SettingMustFollowTableAfterOneBlankLine()
    {
        var text = WithTable("| a |\n|---|\n| 1 |", "");
        Assert.Empty(Markup.Export(text).Problems);
        Assert.Contains("対象の表がありません", Assert.Single(Markup.Export(text.Replace("\n\n<", "\n\n\n<")).Problems));
        Assert.Contains("対象の表がありません", Assert.Single(Markup.Export(text.Replace("\n\n<", "\n\n文\n\n<")).Problems));
        Assert.Contains("ファイルの先頭", Assert.Single(Markup.Export("文\n\n<!-- kinoko-document\n{\"v\":1}\n-->\n").Problems));
    }

    [Theory]
    [InlineData("# <!-- kinoko-text {\"v\":1,\"bold\":true} -->題<!-- /kinoko-text -->")]
    [InlineData("- <!-- kinoko-text {\"v\":1,\"bold\":true} -->項目<!-- /kinoko-text -->")]
    [InlineData("**<!-- kinoko-text {\"v\":1,\"bold\":true} -->太字<!-- /kinoko-text -->**")]
    [InlineData("<!-- kinoko-text {\"v\":1,\"bold\":true} -->一\n二<!-- /kinoko-text -->")]
    [InlineData("<!-- kinoko-text {\"v\":1,\"bold\":true} --><!-- /kinoko-text -->")]
    [InlineData("<!-- kinoko-text {\"v\":1,\"bold\":true} -->*強調*<!-- /kinoko-text -->")]
    [InlineData("<!-- kinoko-text {\"v\":1,\"bold\":true} -->一<!-- kinoko-text {\"v\":1,\"bold\":true} -->二<!-- /kinoko-text --><!-- /kinoko-text -->")]
    [InlineData("一<!-- /kinoko-text -->")]
    [InlineData("一<!-- kinoko-formula 1 -->")]
    public void TextStyleIsLimitedToPlainTextInParagraph(string text)
    {
        Assert.Single(Markup.Export(text).Problems);
        var html = Render(text);
        Assert.Contains("class=\"problem\"", html);
        Assert.DoesNotContain("<span style", html);
    }

    [Fact]
    public void TextStyleCanStartParagraph() => Assert.StartsWith("<p><span style=\"font-weight:bold\">注意</span>：本文</p>",
        Render("<!-- kinoko-text {\"v\":1,\"bold\":true} -->注意<!-- /kinoko-text -->：本文"));

    [Fact]
    public void RemovingCommentMustNotCreateOtherSyntax() =>
        Assert.Contains("別の記法", Assert.Single(Markup.Export("1<!-- kinoko-text {\"v\":1,\"bold\":true} -->.<!-- /kinoko-text --> 一").Problems));

    [Fact]
    public void KeepsLinePositionsAfterSettings()
    {
        var html = MarkdownPreview.Render(Sample, includeLines: true, format: DocumentFormat.Kinoko);
        int line = Sample.Split('\n').ToList().FindIndex(text => text.StartsWith("## 登録時"));
        Assert.Contains($"<h2 data-line=\"{line}\"", html);
        Assert.Matches("<table [^>]*data-line=\"13\" data-end=\"19\"", html);
    }

    [Fact]
    public void FindsSettingsBeforeEnablingThem()
    {
        Assert.Equal(["1行目：ページ設定", "12行目：文字の書式", "21行目：表の書式（user-fields）"], Markup.FindSettings(Sample));
        Assert.Empty(Markup.FindSettings(Standard));
        Assert.Single(Markup.FindSettings("<!-- kinoko-table\n{}\n-->"));
    }

    [Fact]
    public void UsesPaperAndMarginOfDocument()
    {
        var html = MarkdownPreview.Render("本文", print: new(false, false, new("A3", true, [10, 11, 12, 13])), format: DocumentFormat.Kinoko);
        Assert.Contains("size:A3 portrait;margin:10mm 11mm 12mm 13mm", html);
        // 向きを変えて印刷できる範囲がなくなる余白は使わない。
        Assert.Equal([16, 16, 16, 16], new PrintLayout(true, false, new("A4", false, [105, 0, 105, 0])).MarginMm);
    }

    [Theory]
    [InlineData("#E6F3EF", "#172f36")]
    [InlineData("#174D46", "#ffffff")]
    public void FillAloneGetsReadableInk(string fill, string ink) =>
        Assert.Equal($"background:{fill};color:{ink}", (KinokoStyle.Empty with { Fill = fill }).GetCss());
}
