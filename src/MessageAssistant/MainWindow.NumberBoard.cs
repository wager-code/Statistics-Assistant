using MessageAssistant.Core;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    private NumberBoardSnapshot? _numberBoardSnapshot;
    private bool _boardAdding, _boardDeleting, _boardPartitionRendering;
    private static SolidColorBrush BoardColor(byte gray) => new(ColorHelper.FromArgb(255, gray, gray, gray));
    private void RenderNumberBoard(NumberBoardSnapshot snapshot)
    {
        _numberBoardSnapshot = snapshot;
        var previousContext = (BoardPartitionBox.SelectedItem as NumberBoardPartition)?.Context ?? new BetContext(BetMarket.Macau, BetPlay.Flat);
        _boardPartitionRendering = true;
        BoardPartitionBox.ItemsSource = snapshot.Partitions;
        BoardPartitionBox.SelectedItem = snapshot.Partitions.FirstOrDefault(p => p.Context == previousContext);
        _boardPartitionRendering = false;
        BoardMessages.ItemsSource = snapshot.Recent.Reverse().ToArray();
        BoardEmpty.Visibility = snapshot.Keys.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BoardCount.Text = $"已添加消息 · {snapshot.Keys.Count} 条";
        BoardScopeText.Text = snapshot.Filter.Label + " · " + (snapshot.Filter.Window is null ? "全部时间" : OverviewTime.Describe(snapshot.Filter.Window))
            + " · " + (snapshot.Filter.Group.Length == 0 ? "全部群组" : "群组包含：" + snapshot.Filter.Group)
            + (snapshot.Filter.IncludeSynthetic ? " · 含演示数据" : " · 排除演示数据");
        BoardSummary.Text = $"全部分类已计入 {snapshot.IncludedMessages} 条，未计入 {snapshot.ExcludedMessages} 条；金额共 {NumberBoardCsv.Money(snapshot.CombinedAmount)} 元。"
            + (snapshot.Keys.Count > 100 ? "列表显示最近100条，累计包含范围内全部消息。" : "点击原文查看识别字段与人工复核。");
        BoardClearButton.IsEnabled = snapshot.Keys.Count > 0 && !_boardDeleting;
        BoardCopyButton.IsEnabled = !_overviewLoading;
        RenderBoardPartition();
        UpdateBoardInputState();
    }
    private void BoardPartitionChanged(object sender, SelectionChangedEventArgs args)
    { if (_initialized && !_boardPartitionRendering) RenderBoardPartition(); }
    private void RenderBoardPartition()
    {
        if (BoardPartitionBox.SelectedItem is not NumberBoardPartition partition) return;
        BoardNumberTitle.Text = partition.Display + " · 01—49";
        BoardTotal.Text = NumberBoardCsv.Money(partition.NumberAmount);
        DrawNumberCells(NumberGrid, partition.Numbers, false);
        BoardTailPanel.Visibility = partition.TailAmount > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (partition.TailAmount > 0)
        {
            DrawNumberCells(TailGrid, partition.Tails.Where(t => t.Amount > 0).ToArray(), true);
            BoardTailSummary.Text = $"{partition.Display} · 尾组金额 {NumberBoardCsv.Money(partition.TailAmount)} 元 · 号码及尾组共 {NumberBoardCsv.Money(partition.CombinedAmount)} 元";
        }
    }
    private static void DrawNumberCells(Grid grid, IReadOnlyList<NumberTotal> items, bool tails)
    {
        grid.Children.Clear(); grid.ColumnDefinitions.Clear(); grid.RowDefinitions.Clear();
        for (int column = 0; column < 7; column++) grid.ColumnDefinitions.Add(new());
        for (int row = 0; row < (int)Math.Ceiling(items.Count / 7d); row++) grid.RowDefinitions.Add(new() { Height = new GridLength(48) });
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i]; bool positive = item.Amount > 0;
            var stack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock { Text = item.Number + (tails ? "尾组" : ""), FontSize = 10, Foreground = BoardColor(90), TextAlignment = TextAlignment.Center });
            var amount = new TextBlock { Text = NumberBoardCsv.Money(item.Amount), FontSize = 14, Foreground = BoardColor(positive ? (byte)20 : (byte)145),
                FontWeight = positive ? FontWeights.Bold : FontWeights.Normal, TextAlignment = TextAlignment.Center };
            stack.Children.Add(new Viewbox { Child = amount, MaxHeight = 19, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly });
            var cell = new Border { Child = stack, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1),
                BorderBrush = BoardColor(positive ? (byte)207 : (byte)226), Background = BoardColor(positive ? (byte)252 : (byte)244) };
            AutomationProperties.SetName(cell, $"{item.Number}{(tails ? "尾组" : "号")}，累计 {NumberBoardCsv.Money(item.Amount)} 元");
            Grid.SetColumn(cell, i % 7); Grid.SetRow(cell, i / 7); grid.Children.Add(cell);
        }
    }
    private void BoardInputChanged(object sender, TextChangedEventArgs args) { if (_initialized) UpdateBoardInputState(); }
    private void UpdateBoardInputState() => BoardAddButton.IsEnabled = !_boardAdding && _store is not null && !string.IsNullOrWhiteSpace(BoardInput.Text);
    private async void BoardInputKeyDown(object sender, KeyRoutedEventArgs args)
    { if (args.Key == VirtualKey.Enter && !string.IsNullOrWhiteSpace(BoardInput.Text)) { args.Handled = true; await AddBoardMessageAsync(); } }
    private async void BoardAddClick(object sender, RoutedEventArgs args) => await AddBoardMessageAsync();
    private async Task AddBoardMessageAsync()
    {
        if (_boardAdding || string.IsNullOrWhiteSpace(BoardInput.Text)) return;
        _boardAdding = true; UpdateBoardInputState();
        try
        {
            var result = Service.Submit(BoardInput.Text, BoardInputGroup.Text, MessageOrigin.ManualInput);
            BoardInput.Text = "";
            await RefreshOverviewAsync(); UpdateCounts();
            var filter = _numberBoardSnapshot?.Filter;
            bool inScope = filter is not null && (filter.Window?.Contains(result.Message.CreatedAt) ?? true)
                && result.Message.GroupName.Contains(filter.Group, StringComparison.OrdinalIgnoreCase);
            BoardAction.Text = result.Duplicate ? "重复消息已存在，未再次累计。" : !inScope ? "已保存；录入时间或群组不在当前筛选内，请调整筛选查看。"
                : result.Message.IsRecognized ? "已添加；请点击原文抽查识别结果。" : "已保存到未归类，原文保留，未计入金额。";
        }
        catch (Exception ex) { BoardAction.Text = ex is ArgumentException ? ex.Message : "添加失败：0x" + ex.HResult.ToString("X8"); }
        finally { _boardAdding = false; UpdateBoardInputState(); }
    }
    private void BoardOpenClick(object sender, RoutedEventArgs args)
    { if (sender is FrameworkElement { Tag: BoardRow row } && _numberBoardSnapshot is not null) OpenOverviewRecords(row.Message.IsRecognized ? "recognized" : "unknown", _numberBoardSnapshot.Filter, row.Message); }
    private async void BoardDeleteClick(object sender, RoutedEventArgs args)
    { if (sender is FrameworkElement { Tag: BoardRow row }) await DeleteBoardRowsAsync([new(row.Message.Id, row.Message.Revision)], "删除这条消息？"); }
    private async void BoardClearClick(object sender, RoutedEventArgs args)
    {
        var snapshot = _numberBoardSnapshot;
        if (snapshot is not null && snapshot.Keys.Count > 0)
            await DeleteBoardRowsAsync(snapshot.Keys, $"清空当前范围全部分类的 {snapshot.Keys.Count} 条消息？");
    }
    private async Task DeleteBoardRowsAsync(IReadOnlyList<MessageKey> keys, string title)
    {
        if (_boardDeleting || _overviewLoading) return;
        _boardDeleting = true; BoardClearButton.IsEnabled = false;
        try
        {
            var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Title = title,
                Content = "同时删除这些消息的复核历史及关联人工经验，其他范围不受影响。删除后金额会重新计算，此操作不可撤销。",
                PrimaryButtonText = "删除", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            int count = Store.DeleteRecords(keys); await RefreshOverviewAsync(); UpdateCounts();
            BoardAction.Text = $"已删除 {count} 条，累计已重新计算。";
        }
        catch (Exception ex) { BoardAction.Text = ex is InvalidOperationException ? ex.Message : "删除失败：0x" + ex.HResult.ToString("X8"); }
        finally { _boardDeleting = false; BoardClearButton.IsEnabled = _numberBoardSnapshot?.Keys.Count > 0; }
    }
    private void BoardCopyClick(object sender, RoutedEventArgs args)
    {
        if (_overviewLoading || _numberBoardSnapshot is null) return;
        try
        {
            var package = new DataPackage(); package.SetText(NumberBoardCsv.Write(_numberBoardSnapshot));
            Clipboard.SetContent(package); Clipboard.Flush(); BoardAction.Text = "已复制当前范围的号码累计 CSV，可粘贴到表格；号码列请设置为文本以保留前导零。";
        }
        catch (Exception ex) { BoardAction.Text = "复制失败，可使用保存 CSV。错误码：0x" + ex.HResult.ToString("X8"); }
    }
    private async void BoardExportClick(object sender, RoutedEventArgs args)
    {
        var snapshot = _numberBoardSnapshot; if (snapshot is null || _overviewLoading) return;
        try
        {
            var file = await Picker("分类号码金额累计", ".csv", "CSV 累计表").PickSaveFileAsync();
            if (file is not null) { await FileIO.WriteTextAsync(file, NumberBoardCsv.Write(snapshot), Windows.Storage.Streams.UnicodeEncoding.Utf8); BoardAction.Text = "已保存当前范围的金额累计 CSV。"; }
        }
        catch (Exception ex) { BoardAction.Text = "保存失败：0x" + ex.HResult.ToString("X8"); }
    }
    private async void BoardWorkbookExportClick(object sender, RoutedEventArgs args)
    {
        var snapshot = _numberBoardSnapshot; if (snapshot is null || _overviewLoading) return;
        try
        {
            var file = await Picker("分类号码金额统计", ".xlsx", "Excel 工作簿").PickSaveFileAsync();
            if (file is null) return;
            var bytes = await Task.Run(() => NumberBoardWorkbook.Write(snapshot));
            await FileIO.WriteBytesAsync(file, bytes);
            BoardAction.Text = $"已保存Excel：当前范围全部分类、49号汇总、尾组及 {snapshot.ExportRows.Count} 条消息明细。";
        }
        catch (Exception ex) { BoardAction.Text = ex is InvalidOperationException ? ex.Message : "Excel导出失败：0x" + ex.HResult.ToString("X8"); }
    }
}
