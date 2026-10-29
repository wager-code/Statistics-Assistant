using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;
using MessageAssistant.Core;

namespace WeChatUiProbe;

internal sealed record PreviewRow(string At, string Observation, string Raw, string Fields);

internal sealed class ProbeWindow : Window
{
    private readonly TextBox group = new() { Text = "测试群", Width = 200, Margin = new(0, 0, 12, 0) };
    private readonly ComboBox mode = new() { Width = 230, Margin = new(0, 0, 12, 0),
        ItemsSource = new[] { "主窗口 · 当前打开的群", "独立窗口 · 指定群" }, SelectedIndex = 0 };
    private readonly CheckBox consent = new() { Content = "我授权按选定模式只读指定群的当前消息列表；已知可能漏读、重复或截断。", Margin = new(0, 12, 0, 12) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 12, 0, 12) };
    private readonly ObservableCollection<PreviewRow> recognized = [];
    private readonly ObservableCollection<PreviewRow> unclassified = [];
    private CancellationTokenSource? cancellation;
    private ObservationTracker tracker = new();
    private long epoch;
    private int activeWorker;
    private bool firstSnapshot = true;
    private bool closed;

    public ProbeWindow()
    {
        Title = "微信窗口只读验证 V0.2 · 主窗口 / 独立窗口";
        Width = 1060; Height = 730; MinWidth = 760; MinHeight = 520;
        Background = new SolidColorBrush(Color.FromRgb(247, 249, 252));
        FontFamily = new("Microsoft YaHei UI"); FontSize = 14;
        var panel = new DockPanel { Margin = new(24) };
        Content = panel;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); panel.Children.Add(top);
        top.Children.Add(new TextBlock { Text = "微信窗口读取验证", FontSize = 25, FontWeight = FontWeights.SemiBold });
        top.Children.Add(new TextBlock { Text = "主窗口模式无需独立窗口：在微信主窗口点开指定群即可。切到其他聊天会停止；不等于后台监听所有群。", Margin = new(0, 10, 0, 16), TextWrapping = TextWrapping.Wrap });
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(controls);
        controls.Children.Add(mode);
        controls.Children.Add(group);
        controls.Children.Add(Button("开始 / 恢复", Start));
        controls.Children.Add(Button("暂停", (_, _) => Stop("已暂停。暂停期间可能漏读；恢复后只标记为观察结果。")));
        controls.Children.Add(Button("撤销并清空", (_, _) => Revoke()));
        top.Children.Add(consent);
        top.Children.Add(new TextBlock { Text = "仅内存预览，不写入数据库或日志、不自动发送。观测时间不是微信发送时间；不确定发送者和收发方向。图片、语音、系统行与空文本进入未归类。", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray });
        top.Children.Add(status);
        var tabs = new TabControl(); panel.Children.Add(tabs);
        tabs.Items.Add(new TabItem { Header = "已识别 · 待抽查", Content = Grid(recognized) });
        tabs.Items.Add(new TabItem { Header = "未归类 / 其他控件", Content = Grid(unclassified) });
        group.TextChanged += (_, _) => Revoke();
        mode.SelectionChanged += (_, _) => Revoke();
        consent.Unchecked += (_, _) => Revoke();
        Closed += (_, _) => { closed = true; Revoke(); };
        status.Text = "等待授权并开始。程序不会打开或切换微信会话。";
    }

    private static Button Button(string label, RoutedEventHandler action)
    {
        var button = new Button { Content = label, Padding = new(12, 6, 12, 6), Margin = new(0, 0, 8, 0) };
        button.Click += action;
        return button;
    }
    private static DataGrid Grid(ObservableCollection<PreviewRow> rows)
    {
        var grid = new DataGrid { ItemsSource = rows, IsReadOnly = true, AutoGenerateColumns = false,
            CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column };
        grid.Columns.Add(new DataGridTextColumn { Header = "观察时间", Binding = new Binding("At"), Width = 90 });
        grid.Columns.Add(new DataGridTextColumn { Header = "观察阶段", Binding = new Binding("Observation"), Width = 110 });
        grid.Columns.Add(new DataGridTextColumn { Header = "原始控件文本", Binding = new Binding("Raw"), Width = new(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "识别预览 / 说明", Binding = new Binding("Fields"), Width = new(1, DataGridLengthUnitType.Star) });
        return grid;
    }

    private void Start(object sender, RoutedEventArgs args)
    {
        if (consent.IsChecked != true) { status.Text = "请先勾选此群窗口的只读授权。"; return; }
        if (Volatile.Read(ref activeWorker) != 0) { status.Text = "读取线程仍在运行或退出中，请稍后再试。"; return; }
        var target = group.Text.Trim();
        var captureMode = mode.SelectedIndex == 0 ? CaptureMode.MainWindow : CaptureMode.IndependentWindow;
        if (target.Length == 0) { status.Text = "请填写群名。"; return; }
        cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var generation = ++epoch;
        var localTracker = tracker;
        var baseline = firstSnapshot;
        status.Text = captureMode == CaptureMode.MainWindow ? "正在核验微信主窗口当前群标题。" : "正在查找同名独立窗口。";
        Interlocked.Exchange(ref activeWorker, 1);
        var worker = new Thread(() =>
        {
            try
            {
                var binding = UiCapture.FindWindow(target, captureMode, token);
                while (!token.IsCancellationRequested)
                {
                    var snapshot = UiCapture.Read(binding, token);
                    var stage = baseline ? "启动已有控件" : "后续观察控件";
                    var at = DateTimeOffset.Now.ToString("HH:mm:ss");
                    var fresh = snapshot.Where(item => localTracker.Accept(item.RuntimeId, item.ClassName, item.Text))
                        .Select(item => Preview(item, at, stage)).ToArray();
                    token.ThrowIfCancellationRequested();
                    Post(generation, () =>
                    {
                        firstSnapshot = false;
                        foreach (var item in fresh)
                            (item.Recognized ? recognized : unclassified).Add(item.Row);
                        status.Text = $"正在观察“{target}” · 已识别 {recognized.Count} · 未归类 {unclassified.Count}。这是界面控件观察数，不是完整消息数量。";
                    });
                    baseline = false;
                    if (token.WaitHandle.WaitOne(800)) break;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                // Never surface provider exceptions that might contain private text.
                var safe = ex is ProbeBoundaryException
                    ? ex.Message : $"控件读取失败（0x{ex.HResult:X8}），已停止。";
                Post(generation, () => Stop(safe));
            }
            finally { Interlocked.Exchange(ref activeWorker, 0); }
        }) { IsBackground = true, Name = "WeChatUiProbe.ReadOnly" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    private static (bool Recognized, PreviewRow Row) Preview(UiItem item, string at, string stage)
    {
        var result = item.ClassName == "mmui::ChatTextItemView"
            ? NumberAmountParser.Parse(item.Text) : Recognition.Unknown("非纯文字消息控件，不自动解释。");
        var detail = result.IsRecognized
            ? string.Join("；", result.Items.Select(i => i.Display)) + string.Join("；", result.Warnings)
            : result.Evidence;
        return (result.IsRecognized, new(at, stage, string.IsNullOrEmpty(item.Text) ? "[空控件文本]" : item.Text, detail));
    }
    private void Post(long generation, Action action)
    {
        if (closed || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(new Action(() => { if (!closed && epoch == generation && consent.IsChecked == true) action(); }));
    }
    private void Stop(string text)
    {
        ++epoch;
        cancellation?.Cancel();
        status.Text = text;
    }
    private void Revoke()
    {
        Stop("授权已撤销，内存预览已清空。重新勾选后可开始。");
        recognized.Clear(); unclassified.Clear(); tracker = new(); firstSnapshot = true;
        if (consent.IsChecked == true) consent.IsChecked = false;
    }
}
