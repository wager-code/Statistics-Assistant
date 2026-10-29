using MessageAssistant.Core;
using MessageAssistant.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MessageAssistant;
public sealed partial class AuditWorkspace : UserControl
{
    private MessageStore? store;
    private OverviewFilter scope = new(null, "全部时间");
    private RecordAuditSnapshot? snapshot;
    private MessageRecord? selected;
    private CancellationTokenSource? loading;
    private long generation;
    private bool busy;
    private bool queryDirty;
    private string? loadingQuery;
    private bool ScopeMatches => !busy && !queryDirty && snapshot is not null && snapshot.Filter.Query == QueryBox.Text && snapshot.Selection == (AuditSelection)StateBox.SelectedIndex;
    public event Action? Changed;
    public event Action<MessageRecord, OverviewFilter>? OpenRecord;
    public event Action<RecordAuditSnapshot, string>? ExportRequested;
    public AuditWorkspace() => InitializeComponent();
    public void Configure(MessageStore source, OverviewFilter filter)
    {
        store = source; scope = filter; QueryBox.Text = filter.Query;
        ScopeCaption.Text = "继承总览上一次已应用范围：" + filter.Label + " · " + (filter.Window is null ? "全部时间" : OverviewTime.Describe(filter.Window)) + " · " + (filter.Group.Length == 0 ? "全部群组" : filter.Group) + (filter.IncludeSynthetic ? " · 包含演示" : " · 排除演示");
        _ = RefreshAsync();
    }
    public async Task RefreshAsync(string? preferred = null)
    {
        if (store is null) return;
        preferred ??= selected?.Id; long current = ++generation; loading?.Cancel(); loading?.Dispose(); loading = new(); var token = loading.Token;
        busy=true; UpdateButtons();
        ExportExcel.IsEnabled = ExportCsv.IsEnabled = ExportJson.IsEnabled = false;
        SnapshotStatus.Text = "正在读取固定范围快照，暂时保留上次结果…";
        try
        {
            var filter = scope with { Query = QueryBox.Text }; loadingQuery=filter.Query; var state = (AuditSelection)StateBox.SelectedIndex;
            var result = await Task.Run(() => store.GetAuditSnapshot(filter, state, token), token);
            if (current != generation || token.IsCancellationRequested) return;
            snapshot = result;
            queryDirty=false;
            ScopeCounts.Text = $"范围共{result.Counts.Total}条 · 待核对{result.Counts.Pending} · 已复核{result.Counts.Reviewed} · 已排除{result.Counts.Excluded}";
            Records.ItemsSource = result.Records.Take(100).ToArray();
            ListCount.Text = $"当前状态共{result.Records.Count}条，界面显示最近100条；导出包含当前状态的全部记录及其历史。";
            Records.SelectedItem = result.Records.Take(100).FirstOrDefault(x => x.Id == preferred) ?? result.Records.FirstOrDefault();
            if (Records.SelectedItem is null) ShowRecord(null);
            SnapshotStatus.Text = $"快照 {TimeZoneInfo.ConvertTime(result.GeneratedAt, OverviewTime.Zone):HH:mm:ss} · {result.SelectionLabel}。后到或修改的消息将在刷新后显示。";
            ExportExcel.IsEnabled = ExportCsv.IsEnabled = ExportJson.IsEnabled = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (current == generation) SnapshotStatus.Text = Error(ex); }
        finally { if(current==generation){busy=false;loadingQuery=null;UpdateButtons();} }
    }
    private static string Error(Exception ex) => ex is ArgumentException or InvalidOperationException ? ex.Message : $"核对操作未完成（0x{ex.HResult:X8}）。";
    private async void FilterChanged(object sender, SelectionChangedEventArgs e) => await RefreshAsync();
    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();
    public Task RefreshForDataAsync() => queryDirty ? Task.CompletedTask : RefreshAsync();
    private void QueryChanged(object sender, TextChangedEventArgs e)
    {
        if(store is null||ExportExcel is null)return;
        // Delayed TextChanged for the text already being applied must not cancel
        // that refresh or mark its completed matching snapshot as stale.
        if(busy && QueryBox.Text==loadingQuery)return;
        if(!busy && snapshot?.Filter.Query==QueryBox.Text){queryDirty=false;UpdateButtons();return;}
        generation++;loading?.Cancel();busy=false;queryDirty=true;
        ExportExcel.IsEnabled=ExportCsv.IsEnabled=ExportJson.IsEnabled=false;
        SnapshotStatus.Text="搜索尚未应用，请点击“应用 / 刷新”。";UpdateButtons();
    }
    private void SelectedChanged(object sender, SelectionChangedEventArgs e) => ShowRecord(Records.SelectedItem as MessageRecord);
    private void ShowRecord(MessageRecord? record)
    {
        selected = record; ReasonBox.Text = ""; OpenButton.IsEnabled = record is not null;
        SelectedHeading.Text = record is null ? "当前状态没有记录" : record.AuditLabel + " · 修订 " + record.Revision;
        SourceText.Text = record?.SourceEvidence.Display ?? ""; RawText.Text = record?.RawText ?? "";
        OriginalText.Text = record is null ? "" : record.Automatic.Summary + "\n" + record.Automatic.Evidence;
        CurrentText.Text = record is null ? "" : record.Current.Summary + " · " + record.ReviewLabel + "\n" + record.Current.Evidence;
        HistoryText.Text = record is not null && snapshot?.History.TryGetValue(record.Id, out var events) == true && events.Count > 0 ? string.Join("\n\n", events.Select(RecordAudit.HistoryText)) : "尚无操作历史";
        UpdateButtons();
    }
    private void ReasonChanged(object sender, TextChangedEventArgs e) { if (ExcludeButton is not null) UpdateButtons(); }
    private void UpdateButtons()
    {
        ConfirmButton.IsEnabled = ScopeMatches && selected is { ExcludedFromReports: false, IsRecognized: true, IsHumanReviewed: false };
        ExcludeButton.IsEnabled = ScopeMatches && selected is { ExcludedFromReports: false } && !string.IsNullOrWhiteSpace(ReasonBox.Text);
        RestoreButton.IsEnabled = ScopeMatches && selected is { ExcludedFromReports: true } && !string.IsNullOrWhiteSpace(ReasonBox.Text);
        OpenButton.IsEnabled = ScopeMatches && selected is not null;
    }
    private async void DispositionClick(object sender, RoutedEventArgs e)
    {
        if (!ScopeMatches || store is null || selected is null || sender is not Button button) return;
        try { var record = store.SetReportDisposition(selected.Id, selected.Revision, button.Tag?.ToString() == "exclude", ReasonBox.Text); Changed?.Invoke(); await RefreshAsync(record.Id); }
        catch (Exception ex) { SnapshotStatus.Text = Error(ex); }
    }
    private async void ConfirmClick(object sender, RoutedEventArgs e)
    {
        if (!ScopeMatches || store is null || selected is null) return;
        try { var record = new MessageService(store).Review(selected.Id, ReviewStatus.Confirmed, null, null, null, "核对中心确认当前分类", false, expectedRevision: selected.Revision); Changed?.Invoke(); await RefreshAsync(record.Id); }
        catch (Exception ex) { SnapshotStatus.Text = Error(ex); }
    }
    private void OpenClick(object sender, RoutedEventArgs e) { if (ScopeMatches && selected is not null && snapshot is not null) OpenRecord?.Invoke(selected, snapshot.Filter); }
    private void ExportClick(object sender, RoutedEventArgs e) { if (ScopeMatches && snapshot is not null && sender is Button button) ExportRequested?.Invoke(snapshot, button.Tag?.ToString() ?? ".xlsx"); }
    public void Shutdown() { generation++; loading?.Cancel(); loading?.Dispose(); loading = null; }
    public void ShowDetailsForSmoke() => AuditScroll.ChangeView(null,AuditScroll.ScrollableHeight,null);
    public async Task<object> RunSyntheticSmokeAsync()
    {
        if (store is null) throw new InvalidOperationException("No synthetic store");
        StateBox.SelectedIndex = 0; await RefreshAsync();
        if (snapshot?.Counts.Total != 3 || snapshot.Counts.Pending != 3) throw new InvalidOperationException("Initial audit state mismatch");
        selected = snapshot.Records.First(x => x.NativeIdentity is not null); var id = selected.Id; Records.SelectedItem = selected;
        ConfirmClick(this, new RoutedEventArgs()); await RefreshAsync(id);
        if (store.Find(id)?.AuditState != RecordAuditState.Reviewed) throw new InvalidOperationException("Review UI mismatch");
        ReasonBox.Text = "合成排除原因"; DispositionClick(ExcludeButton, new RoutedEventArgs()); await RefreshAsync(id);
        if (store.Find(id)?.AuditState != RecordAuditState.Excluded) throw new InvalidOperationException("Exclude UI mismatch");
        ReasonBox.Text = "合成恢复原因"; DispositionClick(RestoreButton, new RoutedEventArgs()); await RefreshAsync(id);
        if (store.Find(id)?.AuditState != RecordAuditState.Reviewed || store.History(id).Count != 3) throw new InvalidOperationException("Restore UI/history mismatch");
        var current = store.Find(id)!; store.SetReportDisposition(id, current.Revision, true, "制造合成过期修订");
        ConfirmClick(this, new RoutedEventArgs());
        if (!SnapshotStatus.Text.Contains("记录已改变", StringComparison.Ordinal)) throw new InvalidOperationException("Stale review not rejected");
        StateBox.SelectedIndex = 3; await RefreshAsync(id);
        if (snapshot?.Records.Count != 1) throw new InvalidOperationException("Excluded filter mismatch");
        var bytes = RecordAuditExport.Workbook(snapshot);
        QueryBox.Text="尚未应用的合成搜索";
        // WinUI queues TextChanged even when Text is set programmatically. Observe the
        // settled UI just as a user would before the next pointer/keyboard action.
        await Task.Delay(100);
        if(ExportExcel.IsEnabled||OpenButton.IsEnabled)throw new InvalidOperationException($"Dirty search still permits stale-scope actions: dirty={queryDirty}, export={ExportExcel.IsEnabled}, open={OpenButton.IsEnabled}, busy={busy}");
        QueryBox.Text="";await RefreshAsync(id);await Task.Delay(100);
        if(queryDirty||!ExportExcel.IsEnabled||!OpenButton.IsEnabled)throw new InvalidOperationException("Applied search became dirty after delayed TextChanged");
        return new { Records = 3, ReviewedAndRestored = true, Excluded = 1, StaleReviewRejected = true, DirtyScopeBlocked = true, History = 4, WorkbookBytes = bytes.Length, VerifiedSenderClaimed = false };
    }
}
