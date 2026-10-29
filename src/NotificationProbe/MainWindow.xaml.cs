using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NotificationProbe.Core;
using NotificationProbe.Providers;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace NotificationProbe;

public sealed partial class MainWindow : Window
{
    private readonly ProbeSession _session = new();
    private readonly WindowsNotificationProvider _provider = new();
    private readonly ObservableCollection<NotificationSample> _rows = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _polling;
    private bool _authorizing;
    private bool _initialized;
    private bool _closed;
    private string _access = "未请求";
    private string _notice = "请选择目标并勾选授权说明。";
    private bool Ready => WindowsNotificationProvider.HasIdentity && WindowsNotificationProvider.IsSupported;

    public MainWindow()
    {
        InitializeComponent();
        Title = "NotificationProbe · 微信通知接入待验证";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1180, 900));
        NotificationList.ItemsSource = _rows;
        EnvironmentInfo.Title = Ready ? "已检测到包身份与通知监听 API" : "环境不满足：必须作为已注册的 MSIX 应用运行，且系统支持通知监听 API";
        EnvironmentInfo.Message = $"OS {Environment.OSVersion.Version}；PackageIdentity={WindowsNotificationProvider.HasIdentity}；API={WindowsNotificationProvider.IsSupported}";
        EnvironmentInfo.Severity = Ready ? InfoBarSeverity.Informational : InfoBarSeverity.Error;
        _timer.Tick += async (_, _) => await PollAsync();
        Closed += (_, _) => { _closed = true; _timer.Stop(); _session.Revoke(); _rows.Clear(); };
        _initialized = true;
        UpdateUi();
    }

    private async void RefreshAppsClick(object sender, RoutedEventArgs e)
    {
        RefreshAppsButton.IsEnabled = false;
        try
        {
            AppPicker.ItemsSource = await InstalledApps.LoadAsync();
            _notice = "已加载开始菜单身份（未读取通知）。请选择目标；必要时手工修正 AppUserModelId。";
        }
        catch (Exception ex) { _notice = $"应用列表读取失败（0x{ex.HResult:X8}），可手动填写身份。"; }
        finally { RefreshAppsButton.IsEnabled = true; UpdateUi(); }
    }

    private void AppSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppPicker.SelectedItem is InstalledApp app) TargetIdBox.Text = app.AppID;
    }

    private void TargetChanged(object sender, TextChangedEventArgs e)
    {
        if (!_initialized) return;
        StopAndClear();
        ConsentBox.IsChecked = false;
        _notice = "目标已修改，请重新明确授权。";
        UpdateUi();
    }

    private void ConsentChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        if (ConsentBox.IsChecked != true) { StopAndClear(); _notice = "授权勾选已取消，停止并清空。"; }
        UpdateUi();
    }

    private async void AuthorizeClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || _authorizing || ConsentBox.IsChecked != true || string.IsNullOrWhiteSpace(TargetIdBox.Text)) return;
        _authorizing = true;
        _timer.Stop();
        _rows.Clear();
        var lease = _session.BeginAuthorization(TargetIdBox.Text, true);
        UpdateUi();
        try
        {
            var access = await _provider.RequestAccessAsync(); // UI thread, explicit user click.
            if (_closed) return;
            _access = access.ToString();
            if (_session.CompleteAuthorization(lease, access))
            {
                _notice = "读取已启用，仅处理精确匹配的目标应用；空结果不能证明微信无消息。";
                _timer.Start();
                await PollAsync();
            }
            else if (_session.State == ProbeState.PermissionDenied)
                _notice = "Windows 未授权。拒绝后需由本人在系统设置中重新开启。";
        }
        catch (Exception ex) { if (_session.State == ProbeState.AwaitingPermission) _session.Fault(ex.HResult); }
        finally { _authorizing = false; if (!_closed) UpdateUi(); }
    }

    private async Task PollAsync()
    {
        if (_polling || _closed || _session.GetReadLease() is not { } lease) return;
        _polling = true;
        try
        {
            var access = _provider.GetAccess();
            _access = access.ToString();
            if (access != ListenerAccess.Allowed) { _session.PermissionLost(access); return; }
            var snapshot = await _provider.ReadAsync(lease.AppId, () => !_closed && _session.IsCurrent(lease));
            if (!_session.IsCurrent(lease) || _closed) return;
            access = _provider.GetAccess();
            _access = access.ToString();
            if (access != ListenerAccess.Allowed) { _session.PermissionLost(access); return; }
            foreach (var sample in _session.Accept(lease, snapshot)) _rows.Insert(0, sample);
        }
        catch (Exception ex) { if (_session.IsCurrent(lease)) _session.Fault(ex.HResult); }
        finally
        {
            _polling = false;
            if (_session.State != ProbeState.Running) _timer.Stop();
            if (!_closed) UpdateUi();
        }
    }

    private void PauseClick(object sender, RoutedEventArgs e)
    {
        _timer.Stop(); _session.Pause(); _notice = "已暂停；暂停期间无法确认通知变化。"; UpdateUi();
    }

    private async void ResumeClick(object sender, RoutedEventArgs e)
    {
        if (_authorizing) return;
        try
        {
            var access = _provider.GetAccess();
            _access = access.ToString();
            if (_session.Resume(access)) { _timer.Start(); _notice = "已恢复。"; await PollAsync(); }
        }
        catch (Exception ex) { _session.Fault(ex.HResult); }
        UpdateUi();
    }

    private void StopAndClear() { _timer.Stop(); _session.Revoke(); _rows.Clear(); }
    private void RevokeClick(object sender, RoutedEventArgs e)
    {
        StopAndClear(); ConsentBox.IsChecked = false;
        _notice = "本地授权与内存记录已清空。请点击系统权限按钮，由本人关闭本应用的通知读取权限。";
        UpdateUi();
    }

    private async void SettingsClick(object sender, RoutedEventArgs e)
    {
        _timer.Stop(); _session.Pause(); UpdateUi();
        try
        {
            if (!await Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-notifications")))
                _notice = "无法打开该设置页，请手动到 Windows 设置 → 隐私 → 通知，关闭本应用的通知读取权限。";
            else _notice = "已暂停。请在 Windows 设置中确认本应用的通知读取权限；更改后再次授权或恢复。";
        }
        catch (Exception ex) { _notice = $"设置页打开失败（0x{ex.HResult:X8}）。请手工打开隐私 → 通知。"; }
        UpdateUi();
    }

    private void StartComparisonClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!double.IsFinite(ExpectedCountBox.Value) || ExpectedCountBox.Value != Math.Truncate(ExpectedCountBox.Value))
                throw new InvalidOperationException("请输入整数。");
            _session.StartComparison(checked((int)ExpectedCountBox.Value));
            _notice = "对照已开始。请发送带编号的测试文本，并人工检查通知中心、应用身份和探针列表。";
        }
        catch (Exception) { _notice = "需在读取中输入 1–10000 的整数，再开始对照。"; }
        UpdateUi();
    }

    private void RecordOutcomeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            _session.SetManualOutcome(OutcomeBox.SelectedIndex switch { 0 => "VisibleTextObserved", 1 => "NoUsableNotification", _ => "Inconclusive" });
            _timer.Stop(); _notice = "人工结论已记录，读取已暂停。无可用通知时请停止自动接入验证。";
        }
        catch (InvalidOperationException) { _notice = "请先开始人工对照测试。"; }
        UpdateUi();
    }

    private async void ExportReportClick(object sender, RoutedEventArgs e)
    {
        var report = new
        {
            SchemaVersion = 1, GeneratedAt = DateTimeOffset.Now, Evidence = "用户本机探针会话；人工结论不由工具自动判定",
            OsVersion = Environment.OSVersion.Version.ToString(), PackageIdentity = WindowsNotificationProvider.HasIdentity,
            ApiPresent = WindowsNotificationProvider.IsSupported, WindowsAccessLastObserved = _access,
            _session.TargetAppId, State = _session.State.ToString(), _session.StartedAt,
            DistinctNotificationVersions = _session.Samples.Count, _session.SnapshotCount,
            _session.RepeatedObservations, _session.DisappearedFromSnapshot, _session.TargetReadErrors,
            _session.IdentityReadErrors,
            _session.ExpectedTestMessages, _session.ObservedTestVersions, _session.ManualOutcome,
            Limitations = "未核实群名/发送者。重复快照不等于重复消息；消失不等于遗漏；版本数不等于微信消息数。无正文。",
            Audit = _session.Audit.ToArray()
        };
        await SaveJsonAsync("NotificationProbe-report", report);
    }

    private async void ExportTextsClick(object sender, RoutedEventArgs e)
    {
        if (_session.Samples.Count == 0) { _notice = "没有目标通知可导出。"; UpdateUi(); return; }
        // Explicitly labelled action; FileSavePicker requires the user to choose a destination.
        await SaveJsonAsync("NotificationProbe-target-texts", _session.Samples.ToArray());
    }

    private async Task SaveJsonAsync(string name, object value)
    {
        try
        {
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = name };
            picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            // Serialize only after the picker returns and verify the session wasn't revoked while it was open.
            var target = _session.TargetAppId;
            var generation = _session.Generation;
            var count = _session.Samples.Count;
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            if (_closed || generation != _session.Generation || target != _session.TargetAppId || count > _session.Samples.Count)
            { _notice = "授权或会话已改变，导出已取消。"; return; }
            await FileIO.WriteTextAsync(file, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            _notice = "导出完成。已导出的文件不随撤销或退出自动删除。";
        }
        catch (Exception ex) { _notice = $"导出失败（0x{ex.HResult:X8}）。"; }
        finally { if (!_closed) UpdateUi(); }
    }

    private void UpdateUi()
    {
        if (!_initialized || _closed) return;
        var state = _session.State;
        AuthorizeButton.IsEnabled = Ready && !_authorizing && ConsentBox.IsChecked == true && !string.IsNullOrWhiteSpace(TargetIdBox.Text)
            && state is not (ProbeState.Running or ProbeState.AwaitingPermission);
        PauseButton.IsEnabled = state is ProbeState.Running or ProbeState.AwaitingPermission;
        ResumeButton.IsEnabled = !_authorizing && state == ProbeState.Paused;
        var lastAudit = _session.Audit.LastOrDefault();
        StatusText.Text = $"状态：{state} ｜ Windows 权限（最近检查）：{_access}\n{_notice}\n最近事件：{lastAudit?.Code ?? "无"} {lastAudit?.Detail}";
        MetricsText.Text = $"快照 {_session.SnapshotCount} ｜ 不同通知版本 {_session.Samples.Count} ｜ 重复观察 {_session.RepeatedObservations} ｜ 从快照消失 {_session.DisappearedFromSnapshot}（非漏消息）｜ 目标文本读取失败 {_session.TargetReadErrors} ｜ 来源身份读取失败 {_session.IdentityReadErrors}";
        ComparisonText.Text = _session.ExpectedTestMessages is null ? "对照尚未开始；未验证微信读取能力。" :
            $"人工预计 {_session.ExpectedTestMessages} 条 ｜ 本次新增通知版本 {_session.ObservedTestVersions}（不可直接相减当作漏消息）｜ 结论 {_session.ManualOutcome}";
    }
}
