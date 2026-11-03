using MessageAssistant.Core;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;
using Windows.Storage.Streams;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    private bool _overviewInitializing = true, _overviewLoading, _overviewClosed;
    private long _overviewGeneration;
    private CancellationTokenSource? _overviewCancellation;
    private OverviewSnapshot? _overviewSnapshot;
    private TimeWindow? _reviewWindow;
    private bool _reviewIncludeSynthetic = true, _reviewPendingOnly;
    private string? _reviewScopeName;
    private readonly DispatcherTimer _overviewTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    private void InitializeOverview()
    {
        var today = OverviewTime.LocalNow.Date;
        OverviewSingleDate.Date = OverviewTime.Local(today);
        OverviewStartDate.Date = OverviewTime.Local(today); OverviewEndDate.Date = OverviewTime.Local(today);
        OverviewStartTime.Time = TimeSpan.Zero; OverviewEndTime.Time = new TimeSpan(23, 59, 0);
        _overviewInitializing = false;
        RefreshOverviewConversations();ClassificationSegments();
        _overviewTimer.Tick += async (_, _) => { if (_page == "overview" && !_overviewLoading) await RefreshOverviewAsync(); };
        _overviewTimer.Start();
        Closed += (_, _) => { _overviewClosed = true; _overviewGeneration++; _overviewCancellation?.Cancel(); _overviewTimer.Stop(); };
    }
    private OverviewPeriod SelectedPeriod => OverviewPeriodBox.SelectedItem is ComboBoxItem item
        && Enum.TryParse<OverviewPeriod>(item.Tag?.ToString(), out var period) ? period : OverviewPeriod.Today;
    private void SelectOverviewPeriod(OverviewPeriod period) => OverviewPeriodBox.SelectedItem = OverviewPeriodBox.Items
        .OfType<ComboBoxItem>().First(item => item.Tag?.ToString() == period.ToString());
    private void UpdateOverviewMode()
    {
        OverviewSingleDate.Visibility = SelectedPeriod is OverviewPeriod.SingleDate or OverviewPeriod.SelectedWeek or OverviewPeriod.SelectedMonth ? Visibility.Visible : Visibility.Collapsed;
        OverviewSingleDate.Header = SelectedPeriod switch
        {
            OverviewPeriod.SelectedWeek => "选择该周中的一天（周一至周日）",
            OverviewPeriod.SelectedMonth => "选择该月中的一天（完整自然月）",
            _ => "选择日期"
        };
        OverviewCustomPanel.Visibility = SelectedPeriod == OverviewPeriod.Custom ? Visibility.Visible : Visibility.Collapsed;
    }
    private void OverviewPeriodChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _overviewInitializing) return;
        UpdateOverviewMode();
        if (SelectedPeriod is not (OverviewPeriod.Custom or OverviewPeriod.AllTime))
        {
            var window = OverviewTime.Preset(SelectedPeriod, OverviewTime.LocalNow, OverviewSingleDate.Date?.Date);
            if (window is not null)
            {
                _overviewInitializing = true;
                OverviewStartDate.Date = window.From; OverviewEndDate.Date = window.Until.AddTicks(-1);
                OverviewStartTime.Time = TimeZoneInfo.ConvertTime(window.From, OverviewTime.Zone).TimeOfDay;
                OverviewEndTime.Time = new TimeSpan(23, 59, 0);
                _overviewInitializing = false;
            }
        }
        _ = RefreshOverviewAsync();
    }
    private void OverviewDateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    { if (_initialized && !_overviewInitializing) _ = RefreshOverviewAsync(); }
    private void OverviewTimeChanged(object sender, TimePickerValueChangedEventArgs args)
    { if (_initialized && !_overviewInitializing) _ = RefreshOverviewAsync(); }
    private void OverviewSourceChanged(object sender, RoutedEventArgs args)
    { if (_initialized && !_overviewInitializing) _ = RefreshOverviewAsync(); }
    private void OverviewGroupChanged(object sender, TextChangedEventArgs args)
    { if (_initialized && !_overviewInitializing) OverviewStatus.Text = "群组条件已修改，请点击应用/刷新；下方仍显示上次统计。"; }
    private async void OverviewRefreshClick(object sender, RoutedEventArgs args) => await RefreshOverviewAsync();
    private OverviewFilter BuildOverviewFilter()
    {
        TimeWindow? window;
        if (SelectedPeriod == OverviewPeriod.Custom)
        {
            if (OverviewStartDate.Date is null || OverviewEndDate.Date is null) throw new ArgumentException("请选择起止日期。");
            window = OverviewTime.Custom(OverviewStartDate.Date.Value.Date, OverviewStartTime.Time, OverviewEndDate.Date.Value.Date, OverviewEndTime.Time);
        }
        else
        {
            if (SelectedPeriod is OverviewPeriod.SingleDate or OverviewPeriod.SelectedWeek or OverviewPeriod.SelectedMonth && OverviewSingleDate.Date is null) throw new ArgumentException("请选择统计日期。");
            window = OverviewTime.Preset(SelectedPeriod, OverviewTime.LocalNow, OverviewSingleDate.Date?.Date);
        }
        string label = (OverviewPeriodBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "统计范围";
        return new(window, label, OverviewGroupBox.Text.Trim(), OverviewDemoBox.IsChecked == true,Market:_overviewMarket,Play:_overviewPlay){SessionName=_manualEntry?_manualSession?.Name:null};
    }
    private async Task RefreshOverviewAsync()
    {
        if (!_initialized || _overviewInitializing || _overviewClosed || _store is null) return;
        long generation = ++_overviewGeneration;
        _overviewCancellation?.Cancel(); _overviewCancellation?.Dispose();
        _overviewCancellation = new CancellationTokenSource();
        var token = _overviewCancellation.Token;
        _overviewLoading = true; OverviewBusyRing.IsActive = true;
        OverviewApplyButton.IsEnabled = false; OverviewExportButton.IsEnabled = false; AmountExportButton.IsEnabled=false;
        BoardCopyButton.IsEnabled = false; BoardClearButton.IsEnabled = false;
        OverviewStatus.Text = _overviewSnapshot is null ? "正在读取本地统计…" : "正在更新，下方暂时保留上次统计。";
        try
        {
            var filter = BuildOverviewFilter();
            var workspace = await Task.Run(() => Store.GetOverviewWorkspace(filter, token), token);
            if (_overviewClosed || generation != _overviewGeneration) return;
            _overviewSnapshot = workspace.Statistics; RenderOverview(workspace.Statistics); RenderNumberBoard(workspace.Numbers);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_overviewClosed && generation == _overviewGeneration)
            {
                OverviewStatus.Text = (ex is ArgumentException ? ex.Message : $"统计读取失败（0x{ex.HResult:X8}）。")
                    + (_overviewSnapshot is null ? "尚未得到统计结果。" : "筛选未应用，下方仍保留上次统计。") ;
                BoardAction.Text = OverviewStatus.Text;
            }
        }
        finally
        {
            if (!_overviewClosed && generation == _overviewGeneration)
            {
                _overviewLoading = false; OverviewBusyRing.IsActive = false;
                OverviewApplyButton.IsEnabled = true; OverviewExportButton.IsEnabled = _overviewSnapshot is not null; AmountExportButton.IsEnabled=_overviewSnapshot is not null&&!_exportingAmounts;
                BoardCopyButton.IsEnabled = _numberBoardSnapshot is not null; BoardClearButton.IsEnabled = !_boardDeleting && _numberBoardSnapshot?.Keys.Count > 0;
            }
        }
    }
    private void RenderOverview(OverviewSnapshot snapshot)
    {
        OverviewTotal.Text = snapshot.Stats.Total.ToString(); OverviewRecognized.Text = snapshot.Stats.Recognized.ToString();
        OverviewUnknown.Text = snapshot.Stats.Unclassified.ToString(); OverviewPending.Text = snapshot.Stats.PendingReview.ToString();
        OverviewRangeText.Text = snapshot.Filter.Label + " · " + OverviewTime.Describe(snapshot.EffectiveWindow)
            + (snapshot.Filter.Group.Length > 0 ? " · 群组包含：" + snapshot.Filter.Group : "");
        OverviewStatus.Text = $"更新于 {TimeZoneInfo.ConvertTime(snapshot.GeneratedAt, OverviewTime.Zone):MM-dd HH:mm:ss} · 每分钟刷新 · "
            + (snapshot.Filter.IncludeSynthetic ? "包含演示数据" : "已排除演示数据") + " · 手动输入按录入时间统计";
        if (OverviewGroupBox.Text.Trim() != snapshot.Filter.Group) OverviewStatus.Text += " · 群组修改尚未应用";
        OverviewGrain.Text = snapshot.Grain + " · 单位：条";
        OverviewTrendNote.Text = snapshot.Stats.Total == 0 ? "所选范围暂无已保存消息；不代表微信群没有消息。" : "点击柱形查看对应时段消息；首末日期只计所选时间段。";
        OverviewCategoryList.ItemsSource = snapshot.Categories.Take(6).ToArray();
        OverviewCategoryEmpty.Visibility = snapshot.Categories.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OverviewReviewSummary.Text = $"已复核 {snapshot.Stats.Reviewed} 条 / 共 {snapshot.Stats.Total} 条；统计的是范围内消息的当前状态。";
        OverviewGroupSummary.Text = $"涉及 {snapshot.Stats.Groups} 个已指定会话；下方显示前6项，未指定群组单列。";
        OverviewGroupList.ItemsSource = snapshot.GroupCounts.Take(6).ToArray();
        OverviewSourceSummary.Text = snapshot.Sources.Count == 0 ? "暂无来源记录" : string.Join(" · ", snapshot.Sources.Select(s => s.Display));
        OverviewRecentList.ItemsSource = snapshot.Recent.Take(3).ToArray();
        OverviewRecentEmpty.Visibility = snapshot.Recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OverviewRecentEmpty.Text=snapshot.Filter.Play.Length>0||snapshot.Filter.Market.Length>0?"当前彩种／玩法筛选下没有消息，可取消相应筛选查看其他记录。":"当前时间或会话范围没有消息，可调整筛选查看。";
        OverviewTrendTable.ItemsSource = snapshot.Trend;
        DrawOverviewTrend(snapshot);
    }
    private void DrawOverviewTrend(OverviewSnapshot snapshot)
    {
        OverviewTrendGrid.Children.Clear(); OverviewTrendGrid.ColumnDefinitions.Clear();
        long maximum = Math.Max(1, snapshot.Trend.Select(t => t.Count).DefaultIfEmpty(0).Max());
        int labelStep = Math.Max(1, (int)Math.Ceiling(snapshot.Trend.Count / 8d));
        for (int i = 0; i < snapshot.Trend.Count; i++)
        {
            var bucket = snapshot.Trend[i];
            OverviewTrendGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var column = new Grid { Margin = new Thickness(2, 0, 2, 0) };
            column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(155) });
            column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Spacing = 5 };
            stack.Children.Add(new TextBlock { Text = bucket.Count.ToString(), FontSize = 11, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Visibility = snapshot.Trend.Count <= 32 || i % labelStep == 0 ? Visibility.Visible : Visibility.Collapsed });
            stack.Children.Add(new Border { Height = bucket.Count == 0 ? 1 : Math.Max(3, bucket.Count / (double)maximum * 122),
                MaxWidth = 34, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(4, 4, 0, 0),
                Background = new SolidColorBrush(bucket.Count == 0 ? ColorHelper.FromArgb(255, 207, 222, 212) : ColorHelper.FromArgb(255, 23, 132, 98)) });
            column.Children.Add(stack);
            var dateLabel = new TextBlock { Text = i % labelStep == 0 || i == snapshot.Trend.Count - 1 ? bucket.Label : "", FontSize = 10,
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) };
            Grid.SetRow(dateLabel, 1); column.Children.Add(dateLabel);
            var button = new Button { Content = column, Padding = new Thickness(0), BorderThickness = new Thickness(0), MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = new SolidColorBrush(Colors.Transparent), VerticalAlignment = VerticalAlignment.Stretch };
            AutomationProperties.SetName(button, bucket.Display + "；" + OverviewTime.Describe(new(bucket.From, bucket.Until)));
            ToolTipService.SetToolTip(button, bucket.Display + "\n" + OverviewTime.Describe(new(bucket.From, bucket.Until)));
            button.Click += (_, _) => OpenOverviewRecords("all", snapshot.Filter with { Window = new(bucket.From, bucket.Until), Label = snapshot.Filter.Label + " / " + bucket.Label });
            Grid.SetColumn(button, i); OverviewTrendGrid.Children.Add(button);
        }
    }
    private void OverviewOpenClick(object sender, RoutedEventArgs args)
    { if (_overviewSnapshot is not null && sender is FrameworkElement element) OpenOverviewRecords(element.Tag?.ToString() ?? "all", _overviewSnapshot.Filter); }
    private void OpenOverviewRecords(string kind, OverviewFilter filter, MessageRecord? selected = null)
    {
        if (_overviewLoading) { Show("正在更新统计，请稍后再打开消息。"); return; }
        _reviewWindow = filter.Window; _reviewIncludeSynthetic = filter.IncludeSynthetic; _reviewPendingOnly = kind == "pending";
        _reviewMarket=filter.Market;_reviewPlay=filter.Play;
        _reviewScopeName = filter.Label; GroupSearchBox.Text = filter.Group; SearchBox.Text = "";
        _selectedId = selected?.Id;
        SelectPage(kind == "unknown" ? "unknown" : kind is "recognized" or "pending" ? "recognized" : "messages");
        if (selected is not null) RefreshMessages(selected.Id);
    }
    private void OverviewRecentSelected(object sender, SelectionChangedEventArgs args)
    {
        if (OverviewRecentList.SelectedItem is MessageRecord record && _overviewSnapshot is not null)
            OpenOverviewRecords(record.IsRecognized ? "recognized" : "unknown", _overviewSnapshot.Filter, record);
    }
    private void ResetReviewScope()
    { _reviewWindow = null; _reviewIncludeSynthetic = true; _reviewPendingOnly = false; _reviewScopeName = null;_reviewMarket=_reviewPlay=""; }
    private void ClearReviewTimeClick(object sender, RoutedEventArgs args) => Run(() => { ResetReviewScope(); RefreshMessages(); });
    private void UpdateReviewScopeHint()
    {
        bool scoped = _reviewScopeName is not null || _reviewWindow is not null || !_reviewIncludeSynthetic || _reviewPendingOnly;
        ReviewTimeFilterBar.Visibility = scoped ? Visibility.Visible : Visibility.Collapsed;
        string scopeText=_reviewScopeName??"全部时间";
        if(_reviewWindow is not null)scopeText+=" · "+OverviewTime.Describe(_reviewWindow);else if(scopeText!="全部时间")scopeText+=" · 全部时间";
        ReviewTimeFilterText.Text = scopeText + (_reviewIncludeSynthetic ? " · 含演示" : " · 排除演示") + (_reviewPendingOnly ? " · 仅待复核" : "");
    }
    private async void OverviewExportClick(object sender, RoutedEventArgs args)
    {
        var snapshot = _overviewSnapshot;
        if (snapshot is null || _overviewLoading) return;
        try
        {
            var file = await Picker("消息总览统计", ".csv", "CSV 统计表").PickSaveFileAsync();
            if (file is null) return;
            await FileIO.WriteTextAsync(file, OverviewCsv.Write(snapshot), UnicodeEncoding.Utf8);
            Show("已导出当前统计快照的数量、趋势、分类与群组；不含消息正文或金额合计。");
        }
        catch (Exception ex) { Show("总览导出失败：0x" + ex.HResult.ToString("X8"), true); }
    }
}
