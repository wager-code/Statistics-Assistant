using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using MessageAssistant.Core;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    // Capture only a new, explicit synthetic-data instance. Never captures other apps or user databases.
    public async Task CapturePreviewAsync(string directory)
    {
        if (!Root.IsLoaded)
        {
            var loaded = new TaskCompletionSource();
            RoutedEventHandler? handler = null;
            handler = (_, _) => { Root.Loaded -= handler; loaded.TrySetResult(); };
            Root.Loaded += handler;
            await loaded.Task;
        }
        SelectPage("input");
        _demoLoading = true;
        InputGroup.Text = "演示群组";
        InputText.Text = "01.02.03.各\n310";
        _syntheticText = InputText.Text;
        _demoLoading = false; _inputOrigin = MessageOrigin.Synthetic;
        InputSource.Text = "来源：演示数据";
        PreviewClick(this, new RoutedEventArgs());
        await CaptureRootAsync(directory, "01-input.png");
        if (_inputOrigin != MessageOrigin.Synthetic || PreviewItems.ItemsSource is not NumberAmount[] { Length: 3 })
            throw new InvalidOperationException("Delayed input event invalidated the rendered preview.");
        SubmitClick(this, new RoutedEventArgs());
        OpenLastClick(this, new RoutedEventArgs());
        await CaptureRootAsync(directory, "02-review.png");
        SelectPage("input");
        _demoLoading = true;
        InputMode.SelectedIndex = 1;
        InputText.Text = "01-02-03各20米\n04/10\n门特,05.06.各十,\n平特1-2尾各500";
        _syntheticText = InputText.Text;
        _demoLoading = false; _inputOrigin = MessageOrigin.Synthetic;
        PreviewClick(this, new RoutedEventArgs());
        await CaptureRootAsync(directory, "03-batch.png");
        if (_inputOrigin != MessageOrigin.Synthetic || BatchResultList.ItemsSource is not IReadOnlyList<BatchPreview> { Count: 4 })
            throw new InvalidOperationException("Batch preview state did not survive layout events.");
        _demoLoading = true; InputMode.SelectedIndex = 0;
        InputText.Text = "平特1-2尾各500"; _syntheticText = InputText.Text;
        _demoLoading = false; _inputOrigin = MessageOrigin.Synthetic;
        PreviewClick(this, new RoutedEventArgs());
        await CaptureRootAsync(directory, "04-tail-groups.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040, 900));
        await Task.Delay(300); ApplyAdaptiveLayout();
        await CaptureRootAsync(directory, "05-compact-input.png");
        if (Grid.GetRow(PreviewCard) != 1) throw new InvalidOperationException("Compact layout did not stack input and results.");
        SelectPage("recognized");
        await CaptureRootAsync(directory, "06-compact-review.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380, 950)); await Task.Delay(250); ApplyAdaptiveLayout();
        SelectPage("overview"); await RefreshOverviewAsync();
        await CaptureRootAsync(directory, "07-overview-empty.png");
        SeedOverviewCaptureData();
        OverviewDemoBox.IsChecked = true; SelectOverviewPeriod(OverviewPeriod.Last7Days); await RefreshOverviewAsync();
        OverviewPage.ChangeView(null, 0, null);
        await CaptureRootAsync(directory, "08-overview-seven-days.png");
        if (_overviewSnapshot?.Trend.Count != 7 || _overviewSnapshot.Stats.Total != 33)
            throw new InvalidOperationException("Overview capture fixture statistics mismatch.");
        _overviewInitializing = true; SelectOverviewPeriod(OverviewPeriod.Custom);
        var yesterday = OverviewTime.LocalNow.Date.AddDays(-1);
        OverviewStartDate.Date = OverviewTime.Local(yesterday); OverviewEndDate.Date = OverviewTime.Local(yesterday);
        OverviewStartTime.Time = new(9, 0, 0); OverviewEndTime.Time = new(12, 0, 0);
        _overviewInitializing = false; UpdateOverviewMode(); await RefreshOverviewAsync();
        await CaptureRootAsync(directory, "09-overview-custom.png");
        if (_overviewSnapshot?.Stats.Total != 4) throw new InvalidOperationException("Custom capture count mismatch.");
        OpenOverviewRecords("all", _overviewSnapshot.Filter);
        await CaptureRootAsync(directory, "10-date-filtered-messages.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040, 900)); await Task.Delay(250); ApplyAdaptiveLayout();
        SelectPage("overview"); await RefreshOverviewAsync();
        await CaptureRootAsync(directory, "11-overview-compact.png");
        // A separate synthetic reference state; this process can only start with a new database.
        Store.ClearMessages();
        _overviewInitializing = true; SelectOverviewPeriod(OverviewPeriod.AllTime); OverviewGroupBox.Text = "";
        OverviewDemoBox.IsChecked = true; _overviewInitializing = false; UpdateOverviewMode();
        Service.Submit("07.19.31.43各三十", "演示群组", MessageOrigin.Synthetic);
        await Task.Delay(15);
        Service.Submit("07.19各20", "演示群组", MessageOrigin.Synthetic);
        await RefreshOverviewAsync();
        if (_numberBoardSnapshot?.NumberAmount != 160 || NumberGrid.Children.Count != 49) throw new InvalidOperationException("Reference amount/cell mismatch.");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380, 1150)); await Task.Delay(250); ApplyAdaptiveLayout();
        NumberBoardCard.Width = 700;
        OverviewPage.ChangeView(null, 0, null, true);
        await CaptureElementAsync(NumberBoardCard, directory, "12-number-board-reference.png");
        NumberBoardCard.Width = double.NaN;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380, 1100)); await Task.Delay(250); ApplyAdaptiveLayout();
        await CaptureRootAsync(directory, "13-number-board-desktop.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040, 1050)); await Task.Delay(250); ApplyAdaptiveLayout();
        await CaptureRootAsync(directory, "14-number-board-compact.png");
        Service.Submit("平特1-2尾各500", "演示群组", MessageOrigin.Synthetic);
        Service.Submit("SYNTHETIC 未归类消息", "演示群组", MessageOrigin.Synthetic);
        await RefreshOverviewAsync();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380, 1350)); await Task.Delay(250); ApplyAdaptiveLayout();
        await CaptureRootAsync(directory, "15-number-board-tail-unknown.png");
        _overviewInitializing = true; SelectOverviewPeriod(OverviewPeriod.Custom);
        var currentDay = OverviewTime.LocalNow.Date;
        OverviewStartDate.Date = OverviewTime.Local(currentDay); OverviewEndDate.Date = OverviewTime.Local(currentDay);
        OverviewStartTime.Time = TimeSpan.Zero; OverviewEndTime.Time = new(23,59,0);
        _overviewInitializing = false; UpdateOverviewMode(); BoardFilterExpander.IsExpanded = true;
        await RefreshOverviewAsync();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380, 1100)); await Task.Delay(250); ApplyAdaptiveLayout();
        await CaptureRootAsync(directory, "16-number-board-custom-filter.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040, 1100)); await Task.Delay(250); ApplyAdaptiveLayout();
        await CaptureRootAsync(directory, "17-number-board-custom-compact.png");
    }
    private async Task CaptureRootAsync(string directory, string name)
        => await CaptureElementAsync(Root, directory, name);
    private async Task CaptureElementAsync(FrameworkElement element, string directory, string name)
    {
        Root.UpdateLayout();
        await Task.Delay(350);
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        var buffer = await bitmap.GetPixelsAsync();
        byte[] bytes = new byte[buffer.Length];
        using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(bytes);
        var folder = await StorageFolder.GetFolderFromPathAsync(directory);
        var file = await folder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
        using var stream = await file.OpenAsync(FileAccessMode.ReadWrite);
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, bytes);
        await encoder.FlushAsync();
    }
}
