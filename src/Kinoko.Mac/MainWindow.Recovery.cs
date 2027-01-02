using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using Kinoko.Core;

namespace Kinoko.Mac;

// 異常終了に備えた復元データを扱う。
public partial class MainWindow
{
    // 仕様の上限30秒に対し、書込時間と起動時期のずれを見込んで短くする。
    private static readonly TimeSpan RecoveryInterval = TimeSpan.FromSeconds(10);
    private RecoveryStore? _recovery;
    private DispatcherTimer? _recoveryTimer;
    private bool _isSavingRecovery;
    private (DocumentTab Tab, string Text)? _beforeComposition;

    /// <summary>未保存の文書の記録を始め、前回の未保存分があれば復元を案内する。画面を表示した後に呼ぶ。</summary>
    public async Task StartRecoveryAsync(string folder)
    {
        try
        {
            var protection = new FileKeyProtection(Path.Combine(folder, "recovery.key"));
            _recovery = new RecoveryStore(Path.Combine(folder, "Recovery"), protection.Protect, protection.Unprotect);
            _recoveryTimer = new DispatcherTimer(RecoveryInterval, DispatcherPriority.Background, async (_, _) => await SaveRecoveryAsync());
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
            var selected = await RecoveryDialog.ShowAsync(this, candidates);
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
        if (_recovery is null || _isSavingRecovery) return;
        _isSavingRecovery = true;
        try
        {
            // 変換中の文書は、確定前の文字を含まない変換開始時の内容を残す。
            await _recovery.UpdateAsync([.. _model.Tabs.Select(tab =>
                (tab.Document, Editor.IsComposing && _beforeComposition is { } before && before.Tab == tab ? before.Text : tab.Source))]);
            ReportRecovery(null);
        }
        catch (Exception ex) when (RecoveryStore.IsRecoveryError(ex))
        {
            ReportRecovery(ex);
        }
        finally
        {
            _isSavingRecovery = false;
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
        RecoveryWarning.IsVisible = error is not null;
        ToolTip.SetTip(RecoveryWarning, error is null ? null : DocumentWorkflow.Describe(error));
    }

    /// <summary>正常に終了するときに、使い終えた記録を片付ける。</summary>
    public void CloseRecovery()
    {
        _recoveryTimer?.Stop();
        try
        {
            _recovery?.Dispose();
        }
        catch (Exception ex) when (RecoveryStore.IsRecoveryError(ex))
        {
            Trace.TraceWarning("復元データを片付けられません: " + ex.GetType().Name);
        }
    }
}
