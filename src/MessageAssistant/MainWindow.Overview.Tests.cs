using System.Text.Json;
using System.Text.Json.Nodes;
using MessageAssistant.Core;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    public async Task<object> RunWorkflowWithOverviewSmokeAsync()
    {
        var original = RunWorkflowSmoke();
        void Check(bool condition, string reason) { if (!condition) throw new InvalidOperationException("Overview UI smoke: " + reason); }
        var today = OverviewTime.LocalNow.Date;
        _overviewInitializing = true; OverviewPeriodBox.SelectedIndex = 0; OverviewGroupBox.Text = ""; OverviewDemoBox.IsChecked = false; _overviewInitializing = false;
        SelectPage("overview"); await RefreshOverviewAsync();
        Check(_overviewSnapshot?.Stats.Total == 0 && OverviewTotal.Text == "0", "demo source excluded");
        long all = Store.Stats().Total;
        OverviewDemoBox.IsChecked = true; await RefreshOverviewAsync();
        Check(_overviewSnapshot?.Stats.Total == all, "include demo");
        // Rapid changes must not publish the previous filter after the latest one.
        OverviewPeriodBox.SelectedIndex = 2;
        OverviewPeriodBox.SelectedIndex = 6;
        OverviewSingleDate.Date = OverviewTime.Local(today.AddDays(-2));
        await RefreshOverviewAsync();
        Check(_overviewSnapshot?.Stats.Total == 0 && _overviewSnapshot.Filter.Window!.From.Date == today.AddDays(-2), "last requested date wins");
        _overviewInitializing = true; OverviewPeriodBox.SelectedIndex = 7;
        OverviewStartDate.Date = OverviewTime.Local(today); OverviewEndDate.Date = OverviewTime.Local(today);
        OverviewStartTime.Time = TimeSpan.Zero; OverviewEndTime.Time = new(23, 59, 0);
        _overviewInitializing = false; UpdateOverviewMode(); await RefreshOverviewAsync();
        Check(_overviewSnapshot?.Stats.Total == all, "custom full day");
        var good = _overviewSnapshot;
        _overviewInitializing = true; OverviewStartTime.Time = new(18, 0, 0); OverviewEndTime.Time = new(17, 0, 0); _overviewInitializing = false;
        await RefreshOverviewAsync();
        Check(ReferenceEquals(_overviewSnapshot, good) && OverviewStatus.Text.Contains("筛选未应用"), "invalid range preserves prior snapshot explicitly");
        _overviewInitializing = true; OverviewStartTime.Time = TimeSpan.Zero; OverviewEndTime.Time = new(23, 59, 0); _overviewInitializing = false;
        await RefreshOverviewAsync();
        OpenOverviewRecords("all", _overviewSnapshot!.Filter);
        Check(_page == "messages" && _shown.Count == all && _reviewWindow is not null && ReviewTimeFilterBar.Visibility == Microsoft.UI.Xaml.Visibility.Visible, "drilldown keeps date/source");
        OpenOverviewRecords("pending", _overviewSnapshot.Filter);
        Check(_shown.All(m => m.ReviewStatus == ReviewStatus.Unreviewed && m.IsRecognized), "pending drilldown");
        ClearReviewTimeClick(this, new Microsoft.UI.Xaml.RoutedEventArgs());
        Check(_reviewWindow is null && !_reviewPendingOnly && _reviewIncludeSynthetic, "clear filter");
        var report = JsonSerializer.SerializeToNode(original, AssistantJson.Options)!.AsObject();
        report["OverviewDateSourceFilter"] = true; report["OverviewLatestRequestWins"] = true;
        report["OverviewInvalidRangeGuard"] = true; report["OverviewDrilldownAndClear"] = true;
        // Synthetic-only native workflow, exercising the same quick-entry handler and renderer.
        Store.ClearMessages();
        _overviewInitializing = true; OverviewPeriodBox.SelectedIndex = 8; OverviewGroupBox.Text = "";
        OverviewDemoBox.IsChecked = true; _overviewInitializing = false;
        SelectPage("overview"); await RefreshOverviewAsync();
        BoardInput.Text = "07.19.31.43各三十"; await AddBoardMessageAsync();
        BoardInput.Text = "07.19各20"; await AddBoardMessageAsync();
        Check(BoardTotal.Text == "160" && NumberGrid.Children.Count == 49 && _numberBoardSnapshot?.IncludedMessages == 2, "quick entry 160/49 cells");
        BoardInput.Text = "07.19各20"; await AddBoardMessageAsync();
        Check(BoardTotal.Text == "160" && BoardAction.Text.Contains("重复"), "quick entry dedup");
        var boardRecord = _numberBoardSnapshot!.Recent[0].Message;
        Service.Review(boardRecord.Id, ReviewStatus.Corrected, "号码", "01", "5", null, false); await RefreshOverviewAsync();
        Check(BoardTotal.Text == "125" && _numberBoardSnapshot!.Numbers[0].Amount == 5, "current correction recalculates");
        Service.UndoReview(boardRecord.Id); await RefreshOverviewAsync();
        Check(BoardTotal.Text == "160", "undo recalculates");
        Check(NumberBoardCsv.Write(_numberBoardSnapshot!).Contains("合计,号码金额,160"), "CSV matches snapshot");
        var current = Store.Find(boardRecord.Id)!;
        Store.DeleteRecords([new(current.Id,current.Revision)]); await RefreshOverviewAsync();
        Check(BoardTotal.Text == "120", "delete recalculates");
        Store.DeleteRecords(_numberBoardSnapshot!.Keys); await RefreshOverviewAsync();
        Check(BoardTotal.Text == "0" && BoardEmpty.Visibility == Microsoft.UI.Xaml.Visibility.Visible, "clear shows empty");
        report["AggregateAmountCalculated"] = true; report["Reference160Yuan"] = true;
        report["NumberGrid49Cells"] = true; report["QuickEntryDedupCorrectionUndoDelete"] = true;
        report["AmountCsvSnapshot"] = true; report["ClipboardAndNativeDialogsManuallyTested"] = false;
        return report;
    }
    private void SeedOverviewCaptureData()
    {
        var today = OverviewTime.LocalNow.Date;
        int[] counts = [2, 4, 3, 6, 5, 8, 4];
        var records = new List<MessageRecord>(); int ordinal = 0;
        for (int d = 0; d < counts.Length; d++)
        {
            for (int i = 0; i < counts[d]; i++)
            {
                ordinal++;
                string group = i % 3 == 0 ? "演示群 A" : "演示群 B";
                string raw = ordinal % 4 == 0 ? "SYNTHETIC 待判断演示 " + ordinal
                    : ordinal % 5 == 0 ? "SYNTHETIC 会议演示 " + ordinal : $"01.02各{10 + ordinal}米";
                var result = Service.Preview(raw, group, MessageOrigin.Synthetic);
                var at = OverviewTime.Local(today.AddDays(d - 6).AddHours(9 + i));
                var review = result.IsRecognized && ordinal % 3 == 0 ? ReviewStatus.Confirmed : ReviewStatus.Unreviewed;
                records.Add(new(Guid.NewGuid().ToString("N"), TextIdentity.Fingerprint(group, raw, MessageOrigin.Synthetic), group, raw,
                    MessageOrigin.Synthetic, at, result, result, review, ReviewedAt: review == ReviewStatus.Confirmed ? at.AddMinutes(1) : null));
            }
        }
        Store.AddBatch(records);
    }
}
