using System.Text.Json;
using System.Text.Json.Nodes;
using MessageAssistant.Core;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    public async Task<object> RunWorkflowWithOverviewSmokeAsync()
    {
        var original = RunWorkflowSmoke();
        var visibleNavigation=Navigation.Items.OfType<Microsoft.UI.Xaml.Controls.ListBoxItem>().Where(x=>x.Visibility==Microsoft.UI.Xaml.Visibility.Visible).Select(x=>x.Tag?.ToString()).ToArray();
        if(!visibleNavigation.SequenceEqual(new[]{"overview","messages","accounts","monitors","settings"}))throw new InvalidOperationException("Primary navigation must include the WeChat account selector");
        SelectPage("input");if(Navigation.SelectedItem is not Microsoft.UI.Xaml.Controls.ListBoxItem {Tag:"overview"})throw new InvalidOperationException("Manual entry parent selection lost");
        WorkspaceRouteClick(new Microsoft.UI.Xaml.Controls.Button{Tag="overview"},new());
        SelectPage("settings");if(SettingsWorkspace.Visibility!=Microsoft.UI.Xaml.Visibility.Visible||_page!="parser")throw new InvalidOperationException("Settings entry unavailable");
        SelectPage("recognized");if(MessageWorkspace.Visibility!=Microsoft.UI.Xaml.Visibility.Visible||RecognizedMessagesTab.IsChecked!=true)throw new InvalidOperationException("Message workspace unavailable");

        void Check(bool condition, string reason) { if (!condition) throw new InvalidOperationException("Overview UI smoke: " + reason); }
        var today = OverviewTime.LocalNow.Date;
        _overviewInitializing = true; SelectOverviewPeriod(OverviewPeriod.Today); OverviewGroupBox.Text = ""; OverviewDemoBox.IsChecked = false; _overviewInitializing = false;
        SelectPage("overview"); await RefreshOverviewAsync();
        Check(_overviewSnapshot?.Stats.Total == 0 && OverviewTotal.Text == "0", "demo source excluded");
        long all = Store.Stats().Total;
        OverviewDemoBox.IsChecked = true; await RefreshOverviewAsync();
        Check(_overviewSnapshot?.Stats.Total == all, "include demo");
        // Rapid changes must not publish the previous filter after the latest one.
        SelectOverviewPeriod(OverviewPeriod.Last7Days);
        SelectOverviewPeriod(OverviewPeriod.SingleDate);
        OverviewSingleDate.Date = OverviewTime.Local(today.AddDays(-2));
        await RefreshOverviewAsync();
        Check(_overviewSnapshot?.Stats.Total == 0 && _overviewSnapshot.Filter.Window!.From.Date == today.AddDays(-2), "last requested date wins");
        _overviewInitializing = true; SelectOverviewPeriod(OverviewPeriod.Custom);
        OverviewStartDate.Date = OverviewTime.Local(today); OverviewEndDate.Date = OverviewTime.Local(today);
        OverviewStartTime.Time = TimeSpan.Zero; OverviewEndTime.Time = new(23, 59, 0);
        _overviewInitializing = false; UpdateOverviewMode(); await RefreshOverviewAsync();
        Check(_overviewSnapshot?.Stats.Total == all, "custom full day");
        // Select by stable tags; reordering the visible presets must not change their meaning.
        foreach(var period in new[]{OverviewPeriod.ThisWeek,OverviewPeriod.PreviousWeek,OverviewPeriod.SelectedWeek,OverviewPeriod.SelectedMonth})
        {
            _overviewInitializing=true; SelectOverviewPeriod(period); OverviewSingleDate.Date=OverviewTime.Local(today); _overviewInitializing=false;
            UpdateOverviewMode(); await RefreshOverviewAsync();
            Check(_overviewSnapshot!.Filter.Window==OverviewTime.Preset(period,OverviewTime.LocalNow,today),"calendar preset reaches shared snapshot");
            Check(OverviewSingleDate.Visibility==(period is OverviewPeriod.SelectedWeek or OverviewPeriod.SelectedMonth?Microsoft.UI.Xaml.Visibility.Visible:Microsoft.UI.Xaml.Visibility.Collapsed),"calendar picker only shown when needed");
        }
        _overviewInitializing=true; SelectOverviewPeriod(OverviewPeriod.SelectedWeek); OverviewSingleDate.Date=null; _overviewInitializing=false;
        var priorCalendar=_overviewSnapshot; await RefreshOverviewAsync();
        Check(ReferenceEquals(priorCalendar,_overviewSnapshot)&&OverviewStatus.Text.Contains("筛选未应用"),"missing calendar selection retains prior applied snapshot");
        _overviewInitializing=true; SelectOverviewPeriod(OverviewPeriod.Custom); OverviewSingleDate.Date=OverviewTime.Local(today); _overviewInitializing=false;
        UpdateOverviewMode(); await RefreshOverviewAsync();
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
        report["NaturalWeekAndSelectedMonthFilters"] = true;
        // Synthetic-only native workflow, exercising the same quick-entry handler and renderer.
        Store.ClearMessages();
        _overviewInitializing = true; SelectOverviewPeriod(OverviewPeriod.AllTime); OverviewGroupBox.Text = "";
        OverviewDemoBox.IsChecked = true; _overviewInitializing = false; UpdateOverviewMode();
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
        var amountSnapshot=Store.GetAuditSnapshot(_overviewSnapshot!.Filter);
        var workbook=AmountReportExport.Workbook(amountSnapshot);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Store.DatabasePath)!,"amount-statistics-synthetic.xlsx"),workbook);
        Check(workbook.Length>1000&&AmountExportButton.IsEnabled,"amount workbook generated and primary export available");
        await CaptureRootAsync(Path.GetDirectoryName(Store.DatabasePath)!,"statistics-wide.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040,950));await Task.Delay(250);ApplyAdaptiveLayout();
        await CaptureRootAsync(Path.GetDirectoryName(Store.DatabasePath)!,"statistics-compact.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380,950));await Task.Delay(250);ApplyAdaptiveLayout();


        // Default message views show business content; full provenance stays collapsed and unchanged.
        var compactFilter=_overviewSnapshot!.Filter;
        OpenOverviewRecords("recognized",compactFilter,Store.Find(boardRecord.Id));
        Check(!DetailTitle.Text.Contains("待人工复核")&&!ReviewDetailsExpander.IsExpanded&&!CorrectionExpander.IsExpanded,"compact recognized view");
        Check(DetailBody.Text==Store.Find(boardRecord.Id)!.RecognitionText&&DetailRaw.Text==Store.Find(boardRecord.Id)!.RawText&&ConfirmSelectionAction.IsEnabled,"raw retained and optional review available");
        Check(Store.Find(boardRecord.Id)!.ReviewStatus==ReviewStatus.Unreviewed,"view does not falsely confirm recognition");
        await CaptureRootAsync(Path.GetDirectoryName(Store.DatabasePath)!,"messages-recognized-wide.png");
        var unknownDisplay=Service.Submit("合成未识别消息","合成界面检查",MessageOrigin.Synthetic).Message;
        OpenOverviewRecords("unknown",compactFilter,unknownDisplay);
        Check(StructuredPane.Visibility==Microsoft.UI.Xaml.Visibility.Collapsed&&!ConfirmSelectionAction.IsEnabled&&EditSelectedButton.IsEnabled,"unknown state has no empty amount panel or confirmation");
        EditSelectedClick(EditSelectedButton,new());Check(CorrectionExpander.IsExpanded&&CorrectionExpander.Visibility==Microsoft.UI.Xaml.Visibility.Visible,"single edit action opens fields");
        CorrectionExpander.IsExpanded=false;
        for(int wait=0;wait<25&&CorrectionExpander.Visibility!=Microsoft.UI.Xaml.Visibility.Collapsed;wait++)await Task.Delay(30);
        Check(CorrectionExpander.Visibility==Microsoft.UI.Xaml.Visibility.Collapsed,"closed edit form disappears without duplicate entry");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040,950));await Task.Delay(250);ApplyAdaptiveLayout();
        await CaptureRootAsync(Path.GetDirectoryName(Store.DatabasePath)!,"messages-unknown-compact.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380,950));await Task.Delay(250);ApplyAdaptiveLayout();
        OpenOverviewRecords("all",compactFilter,Store.Find(boardRecord.Id));
        await CaptureRootAsync(Path.GetDirectoryName(Store.DatabasePath)!,"messages-all-wide.png");
        SelectPage("overview");await RefreshOverviewAsync();
        report["CompactMessagesWithoutMandatoryConfirmation"]=true;report["OriginalAndHistoryPreservedBehindDetails"]=true;
        var current = Store.Find(boardRecord.Id)!;
        Store.DeleteRecords([new(current.Id,current.Revision)]); await RefreshOverviewAsync();
        Check(BoardTotal.Text == "120", "delete recalculates");
        Store.DeleteRecords(_numberBoardSnapshot!.Keys); await RefreshOverviewAsync();
        Check(BoardTotal.Text == "0" && BoardEmpty.Visibility == Microsoft.UI.Xaml.Visibility.Visible, "clear shows empty");
        report["AggregateAmountCalculated"] = true; report["Reference160Yuan"] = true;
        SelectPage("alerts");report["AlertSettingsWorkflow"]=JsonSerializer.SerializeToNode(AlertPage.RunSmoke(),AssistantJson.Options);report["StartupSettingsWorkflow"]=JsonSerializer.SerializeToNode(await AlertPage.RunStartupSmokeAsync(),AssistantJson.Options);SelectPage("overview");
        report["NumberGrid49Cells"] = true; report["QuickEntryDedupCorrectionUndoDelete"] = true;
        report["FivePrimaryNavigationEntries"] = true;report["AmountWorkbookSnapshot"] = true;
        report["ReconciliationWorkflow"]=JsonSerializer.SerializeToNode(await RunReconciliationSmokeAsync(Path.GetDirectoryName(Store.DatabasePath)!),AssistantJson.Options);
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
