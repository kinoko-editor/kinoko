using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;
using Kinoko.Core;

namespace Kinoko.App;

// 最近開いたファイルと、異常終了に備えた復元データを扱う。
public partial class MainWindow
{
    // 仕様の上限30秒に対し、書込時間と起動時期のずれを見込んで短くする。
    private static readonly TimeSpan RecoveryInterval = TimeSpan.FromSeconds(10);
    private RecentFiles? _recent;
    private RecoveryStore? _recovery;
    private DispatcherTimer? _recoveryTimer;
    private bool _savingRecovery;
    private (DocumentTab Tab, string Text)? _beforeComposition;

    /// <summary>
    /// 利用者別のデータ領域を使い始め、前回の未保存分があれば復元を案内する。
    /// 以前の保存先を渡すと、そこに残る履歴と未保存分も引き継ぐ。
    /// </summary>
    public async Task StartAsync(string dataFolder, string? previousFolder = null)
    {
        _recent = new RecentFiles(Path.Combine(dataFolder, "recent.json"),
            previousFolder is null ? null : Path.Combine(previousFolder, "recent.json"));
        try
        {
            _recovery = new RecoveryStore(Path.Combine(dataFolder, "Recovery"),
                bytes => ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser),
                bytes => ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser),
                previousFolder is null ? null : Path.Combine(previousFolder, "Recovery"));
            _recoveryTimer = new DispatcherTimer { Interval = RecoveryInterval };
            _recoveryTimer.Tick += async (_, _) => await SaveRecoveryAsync();
            _recoveryTimer.Start();
            await RunFileOperationAsync(RestoreDocumentsAsync);
        }
        catch (Exception ex) when (RecoveryStore.IsRecoveryError(ex))
        {
            ReportRecovery(ex);
        }
    }

    private async Task RestoreDocumentsAsync()
    {
        List<(RecoveryCandidate Candidate, string? Error)> candidates = [.. _recovery!.GetCandidates().Select(c => (c, (string?)null))];
        while (candidates.Count > 0)
        {
            var selected = RecoveryDialog.Show(this, candidates);
            candidates = [];
            foreach (var candidate in selected)
            {
                try
                {
                    var document = await _recovery.RestoreAsync(_recovery.Read(candidate.File));
                    AddTab(new DocumentTab(document) { Mode = document.Path is null ? "リッチ編集" : "閲覧" });
                }
                catch (Exception ex) when (RecoveryStore.IsRecoveryError(ex))
                {
                    // 失敗した文書だけを理由とともに再表示し、もう一度試せるようにする。
                    candidates.Add((candidate, DocumentWorkflow.Describe(ex)));
                }
            }
        }
    }

    private async Task SaveRecoveryAsync()
    {
        if (_recovery is null || _savingRecovery) return;
        _savingRecovery = true;
        try
        {
            // 変換中の文書は、確定前の文字を含まない変換開始時の内容を残す。
            await _recovery.UpdateAsync([.. _model.Tabs.Select(tab =>
                (tab.Document, _composing && _beforeComposition is { } before && before.Tab == tab ? before.Text : tab.Source))]);
            ReportRecovery(null);
        }
        catch (Exception ex) when (RecoveryStore.IsRecoveryError(ex))
        {
            ReportRecovery(ex);
        }
        finally
        {
            _savingRecovery = false;
        }
    }

    private async Task ForgetRecoveryAsync(Document document)
    {
        if (_recovery is null) return;
        try
        {
            await _recovery.ForgetAsync(document);
        }
        catch (Exception ex) when (RecoveryStore.IsRecoveryError(ex))
        {
            ReportRecovery(ex);
        }
    }

    private void ReportRecovery(Exception? error)
    {
        RecoveryWarning.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        RecoveryWarning.Text = "⚠ 復元用データを更新できません";
        RecoveryWarning.ToolTip = error is null ? null : DocumentWorkflow.Describe(error);
    }

    private void CloseRecovery()
    {
        _recoveryTimer?.Stop();
        try
        {
            _recovery?.Dispose();
        }
        catch (Exception ex) when (RecoveryStore.IsRecoveryError(ex))
        {
            System.Diagnostics.Trace.TraceWarning("復元データを片付けられません: " + ex.GetType().Name);
        }
    }

    private void UpdateRecent(Action<RecentFiles> update)
    {
        if (_recent is null) return;
        try
        {
            update(_recent);
        }
        catch (Exception ex) when (DocumentWorkflow.IsFileError(ex))
        {
            // 履歴を書けなくても、文書の読込と保存は続ける。
            System.Diagnostics.Trace.TraceWarning("履歴を更新できません: " + ex.GetType().Name);
        }
    }

    private async void OpenRecent(object sender, RoutedEventArgs e) => await RunFileOperationAsync(async () =>
    {
        IReadOnlyList<string> paths = [];
        UpdateRecent(recent => paths = recent.Load());
        if (RecentDialog.Show(this, paths, path => UpdateRecent(recent => recent.Remove(path))) is { } selected)
            await OpenOrChooseAsync(selected);
    });
}
