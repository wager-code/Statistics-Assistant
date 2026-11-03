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
    private bool _boardAdding, _boardDeleting;
    private static SolidColorBrush BoardColor(byte gray) => new(ColorHelper.FromArgb(255, gray, gray, gray));
    private void RenderNumberBoard(NumberBoardSnapshot snapshot)
    {
        _numberBoardSnapshot = snapshot;
        BoardTotal.Text = NumberBoardCsv.Money(snapshot.NumberAmount);
        OverviewMoney.Text=NumberBoardCsv.Money(snapshot.CombinedAmount)+"元";OverviewIncluded.Text=snapshot.IncludedMessages+"条";OverviewOmitted.Text=snapshot.ExcludedMessages+"条";
        var dateLabel=snapshot.Filter.Label+(snapshot.Filter.Window is { } w&&w.Until-w.From<=TimeSpan.FromDays(1)?" "+TimeZoneInfo.ConvertTime(w.From,OverviewTime.Zone).ToString("yyyy-MM-dd"):"");
        OverviewDateButton.Content=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={new SymbolIcon(Symbol.Calendar){Width=16},new TextBlock{Text=dateLabel,FontSize=14}}};
        BoardMessages.ItemsSource = snapshot.Recent.Reverse().ToArray();
        BoardEmpty.Visibility = snapshot.Keys.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BoardCount.Text = $"已添加消息 · {snapshot.Keys.Count} 条";
        BoardScopeText.Text = snapshot.Filter.Label + (snapshot.Filter.Window is null ? "" : " · " + OverviewTime.Describe(snapshot.Filter.Window))
            + " · " + (snapshot.Filter.Group.Length == 0 ? "全部群组" : "群组包含：" + snapshot.Filter.Group)
            + (snapshot.Filter.IncludeSynthetic ? " · 含演示数据" : " · 排除演示数据");
        BoardSummary.Text = $"已计入 {snapshot.IncludedMessages} 条，未计入 {snapshot.ExcludedMessages} 条。当前有效字段包含待核对结果；已排除报告不计入。"
            + (snapshot.Keys.Count > 100 ? "列表显示最近100条，累计包含范围内全部消息。" : "点击原文查看识别字段与人工复核。");
        BoardClearButton.IsEnabled = snapshot.Keys.Count > 0 && !_boardDeleting;
        BoardCopyButton.IsEnabled = !_overviewLoading;AmountExportButton.IsEnabled=!_overviewLoading&&!_exportingAmounts;
        DrawNumberCells(NumberGrid, snapshot.Numbers, false,_manualEntry?35:41);
        BoardTailPanel.Visibility = snapshot.TailAmount > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (snapshot.TailAmount > 0)
        {
            DrawNumberCells(TailGrid, snapshot.Tails.Where(t => t.Amount > 0).ToArray(), true);
            BoardTailSummary.Text = $"尾组金额 {NumberBoardCsv.Money(snapshot.TailAmount)} 元 · 号码及尾组共 {NumberBoardCsv.Money(snapshot.CombinedAmount)} 元";
        }
        UpdateBoardInputState();
    }
    private static void DrawNumberCells(Grid grid, IReadOnlyList<NumberTotal> items, bool tails,double rowHeight=41)
    {
        grid.Children.Clear(); grid.ColumnDefinitions.Clear(); grid.RowDefinitions.Clear();
        for (int column = 0; column < 7; column++) grid.ColumnDefinitions.Add(new());
        for (int row = 0; row < (int)Math.Ceiling(items.Count / 7d); row++) grid.RowDefinitions.Add(new() { Height = new GridLength(rowHeight) });
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i]; bool positive = item.Amount > 0;
            var stack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock { Text = item.Number + (tails ? "尾组" : ""), FontSize = 11, Foreground = BoardColor(90), TextAlignment = TextAlignment.Center });
            var amount = new TextBlock { Text = NumberBoardCsv.Money(item.Amount), FontSize = positive ? 18 : 14, Foreground = BoardColor(positive ? (byte)20 : (byte)145),
                FontWeight = positive ? FontWeights.Bold : FontWeights.Normal, TextAlignment = TextAlignment.Center };
            stack.Children.Add(new Viewbox { Child = amount, MaxHeight = 19, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly });
            if(positive)amount.Foreground=new SolidColorBrush(ColorHelper.FromArgb(255,0,134,93));
            var cell = new Border { Child = stack, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(ColorHelper.FromArgb(255,215,224,229)), Background = new SolidColorBrush(positive?ColorHelper.FromArgb(255,225,246,237):ColorHelper.FromArgb(255,249,250,251)) };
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
        if(_manualEntry){SelectPage("input");return;}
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
            await DeleteBoardRowsAsync(snapshot.Keys, $"清空当前范围的 {snapshot.Keys.Count} 条消息？");
    }
    private async Task DeleteBoardRowsAsync(IReadOnlyList<MessageKey> keys, string title)
    {
        if (_boardDeleting || _overviewLoading) return;
        _boardDeleting = true; BoardClearButton.IsEnabled = false;
        try
        {
            var body=new StackPanel{Spacing=14};body.Children.Add(new TextBlock{Text=$"消息数量　{keys.Count}条\n时间范围　{_overviewSnapshot?.Filter.Label??"所选记录"}",TextWrapping=TextWrapping.Wrap});
            body.Children.Add(new InfoBar{IsOpen=true,IsClosable=false,Severity=InfoBarSeverity.Warning,Message="删除后不可撤销，金额会重新计算。"});
            body.Children.Add(new TextBlock{Text="仅删除本次确认的记录及关联复核历史；新到消息不受影响。",TextWrapping=TextWrapping.Wrap});
            var backup=new Button{Content="先备份数据",HorizontalAlignment=HorizontalAlignment.Left};backup.Click+=(_,_)=>BackupClick(this,new());body.Children.Add(backup);
            var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Title = title,
                Content = body,
                PrimaryButtonText = "删除", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close };
            dialog.Resources["AccentButtonBackground"]=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255,190,45,45));
            if (await DialogPresentation.ShowAsync(dialog) != ContentDialogResult.Primary) return;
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
    private bool _exportingAmounts;
    private async void AmountReportClick(object sender,RoutedEventArgs args)
    {
        if(_exportingAmounts||_overviewLoading||_overviewSnapshot is null)return;
        var filter=_overviewSnapshot.Filter;_exportingAmounts=true;AmountExportButton.IsEnabled=false;
        try{
            var snapshot=await Task.Run(()=>Store.GetAuditSnapshot(filter));
            var summary=new TextBlock{Text=$"时间范围　{snapshot.Filter.Label}\n{(snapshot.Filter.Window is null?"全部时间":OverviewTime.Describe(snapshot.Filter.Window))}\n彩种　{(filter.Market.Length==0?"全部":filter.Market)}\n玩法　{(filter.Play.Length==0?"全部":filter.Play)}\n范围消息　{snapshot.Records.Count}条\n金额合计　{NumberBoardCsv.Money(snapshot.Records.Where(x=>NumberBoardPolicy.ExclusionReason(x)is null).SelectMany(x=>x.Current.Items).Sum(x=>x.Amount))}元\n\n包含号码、尾组、会话汇总及逐项明细。\n仅保存到本机，下一步选择文件位置。",TextWrapping=TextWrapping.Wrap};
            if(await DialogPresentation.ShowAsync(new ContentDialog{XamlRoot=Root.XamlRoot,Title="导出统计",Content=summary,PrimaryButtonText="选择保存位置",CloseButtonText="取消"})!=ContentDialogResult.Primary)return;
            var bytes=await Task.Run(()=>AmountReportExport.Workbook(snapshot));
            var file=await Picker("号码金额统计", ".xlsx", "Excel统计工作簿").PickSaveFileAsync();
            if(file!=null){await FileIO.WriteBytesAsync(file,bytes);Show($"已导出固定范围的{snapshot.Records.Count}条消息，含号码/尾组/群组汇总、逐项明细和未计入记录。");}
        }catch(Exception ex){Show(ex is ArgumentException or InvalidOperationException?ex.Message:$"金额导出失败（0x{ex.HResult:X8}）。",true);}
        finally{_exportingAmounts=false;AmountExportButton.IsEnabled=!_overviewLoading&&_overviewSnapshot!=null;}
    }
    private async void BoardExportClick(object sender, RoutedEventArgs args)
    {
        var snapshot = _numberBoardSnapshot; if (snapshot is null || _overviewLoading) return;
        try
        {
            var file = await Picker("号码金额累计", ".csv", "CSV 累计表").PickSaveFileAsync();
            if (file is not null) { await FileIO.WriteTextAsync(file, NumberBoardCsv.Write(snapshot), Windows.Storage.Streams.UnicodeEncoding.Utf8); BoardAction.Text = "已保存当前范围的金额累计 CSV。"; }
        }
        catch (Exception ex) { BoardAction.Text = "保存失败：0x" + ex.HResult.ToString("X8"); }
    }
}
