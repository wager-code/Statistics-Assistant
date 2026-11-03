using System.Text.Json;
using MessageAssistant.Core;
using MessageAssistant.Receiving;
using MessageAssistant.Storage;
using Microsoft.UI.Xaml;

namespace MessageAssistant;
public sealed partial class MainWindow
{
    private readonly DispatcherTimer captureTimer=new(){Interval=TimeSpan.FromSeconds(2)};
    private readonly DispatcherTimer captureRefresh=new(){Interval=TimeSpan.FromMilliseconds(250)};
    private GroupReceptionController? reception;
    private ReceptionUpdate? lastReceptionUpdate;
    private string? accountIdentityDetail;
    private bool captureEnabled=>reception?.Enabled==true;
    private bool captureClosed=>reception?.IsClosed==true;
    private long duplicateNativeMessages=>reception?.Duplicates??0;
    private void InitializeGroupReception(bool enabled)
    {
        captureRefresh.Tick+=async(_,_)=>{captureRefresh.Stop();if(captureClosed)return;UpdateCounts();if(_page=="overview")await RefreshOverviewAsync();else if(_page=="audit")await AuditPage.RefreshForDataAsync();else if(_page=="alerts")AlertPage.Refresh();else if(IsMessagePage)RefreshMessages();};
        Closed+=(_,_)=>ShutdownGroupReception();
        if(_store is null){RenderReception(new(new(ReceptionPhase.Diagnostic,"验收窗口：自动接收关闭",0,0,0,null),[],0,false));return;}
        reception=MonitoringComposition.CreateReception(_store,enabled,_accountGrant,_clientLocator);
        reception.StatusChanged+=RenderReception;
        reception.ClientObserved+=client=>_ = MonitorPage.ObserveClientAsync(client.Pid,client.Started);
        reception.BusyChanged+=busy=>{if(!captureClosed)ReceivePage.SetContinuousReceiverBusy(busy);};
        reception.MessagesChanged+=()=>{if(!captureRefresh.IsEnabled)captureRefresh.Start();};
        MonitorPage.ConfigurationChanged+=()=>{reception.ConfigurationChanged();_ = PollCaptureAsync();};
        captureTimer.Tick+=async(_,_)=>await PollCaptureAsync();
        reception.Initialize();
        if(captureEnabled){captureTimer.Start();_ = PollCaptureAsync();}
    }
    private Task PollCaptureAsync()=>reception?.PollAsync()??Task.CompletedTask;
    private NativeSubmitResult CommitConfiguredFrame(GroupMonitorPlan plan,IdentityPreviewFrame frame)=>
        reception?.AcceptFrame(plan,frame)??new(NativeSubmitDecision.NotAuthorized);
    private void RenderReception(ReceptionUpdate update)
    {
        if(captureClosed)return;
        var snapshot=update.Status;string state=snapshot.Detail;
        MonitorPage.SetRuntimeState(state,update.ActiveRooms);LiveReceptionText.Text=state;
        CaptureTitle.Text=snapshot.Title;CaptureDetail.Text=snapshot.Detail;CaptureCounts.Text=snapshot.Counts;
        lastReceptionUpdate=update;RenderCompactConnection();
        CaptureRetryButton.IsEnabled=update.Enabled&&snapshot.CanRetry;
        CaptureRetryButton.Visibility=CaptureRetryButton.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        if(_store is null)return;
        // Only lifecycle and counts; raw frames never enter this status file.
        try{File.WriteAllText(Path.Combine(Path.GetDirectoryName(Store.DatabasePath)!,"receiver-status.json"),JsonSerializer.Serialize(new{At=DateTimeOffset.Now,Phase=snapshot.Phase.ToString(),State=state,ActiveGroups=snapshot.ActiveGroups,Saved=snapshot.Saved,Duplicates=snapshot.Duplicates,LastSavedAt=snapshot.LastSavedAt,ProcessId=update.ClientPid,Enabled=update.Enabled}));}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
    }
    private async void RetryCaptureClick(object sender,RoutedEventArgs e){if(reception!=null)await reception.RetryAsync();}
    private async void CompactReceptionClick(object sender,RoutedEventArgs e)
    {
        if(_manualEntry){Show("当前为手动粘贴模式，数据只保存在本机，不连接微信。");return;}
        var dialog=new Microsoft.UI.Xaml.Controls.ContentDialog{XamlRoot=Root.XamlRoot,Title="连接状态",Content=CaptureTitle.Text+"\n"+CaptureDetail.Text+"\n"+CaptureCounts.Text,CloseButtonText="关闭"};
        if(CaptureRetryButton.IsEnabled)dialog.PrimaryButtonText="重试连接";
        if(await dialog.ShowAsync()==Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary&&reception!=null)await reception.RetryAsync();
    }
    private async Task StopForDataRestoreAsync()
    {
        await StopAlertsAsync();
        if(reception!=null)await reception.PauseForRestoreAsync();
        MonitorPage.Configure(Store);captureRefresh.Stop();
    }
    private void ShutdownGroupReception(){captureTimer.Stop();captureRefresh.Stop();reception?.Shutdown();}
    public async Task SuspendAccountReceptionAsync()
    {
        await StopAlertsAsync();captureTimer.Stop();captureRefresh.Stop();MonitorPage.SuspendForAccountChange();
        if(reception!=null)await reception.SuspendForAccountSwitchAsync();
    }
    public void ShowAccountIdentityStatus(string detail)
    {
        CaptureTitle.Text="微信账号";CaptureDetail.Text=detail;LiveReceptionText.Text=detail;
        accountIdentityDetail=detail;RenderCompactConnection();
        WeChatAccountStatus.Text=detail;
        CaptureRetryButton.Visibility=Visibility.Collapsed;
    }
    private void RenderCompactConnection()
    {
        if(_manualEntry){CompactReceptionText.Text="本地粘贴录入";CompactReceptionDot.Fill=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255,0,134,93));return;}
        // A receiver PID is not proof of login. A confirmed account can also
        // have zero monitored groups, before any native receiver is started.
        bool confirmed=_store?.BoundAccount is not null&&_accountGrant();
        var status=lastReceptionUpdate?.Status;
        bool receiving=confirmed&&status?.Phase==ReceptionPhase.Receiving&&status.ActiveGroups>0;
        bool fault=confirmed&&status?.Phase==ReceptionPhase.Faulted;
        if(confirmed){
            bool noGroups=!Store.MonitorTargets().Any(x=>x.Kind==ConversationKind.Group&&x.IsEnabled&&x.Source!="Synthetic");
            CompactReceptionText.Text=receiving?$"接收中 · {status!.ActiveGroups}个群":fault?"微信已连接 · 接收异常":noGroups?"微信已连接 · 未开启监控":status?.Phase==ReceptionPhase.Connecting?"微信已连接 · 正在连接监控":"微信已连接 · 等待接收";
        }else{
            string detail=accountIdentityDetail??"";
            CompactReceptionText.Text=detail.Contains("多个微信",StringComparison.Ordinal)?"请选择微信账号":detail.Contains("未运行",StringComparison.Ordinal)?"所选微信未运行":detail.Contains("未完成",StringComparison.Ordinal)?"账号连接未完成":accountIdentityDetail!=null?"正在确认微信账号":status?.Phase==ReceptionPhase.Diagnostic?"测试窗口 · 接收关闭":"等待微信连接";
        }
        CompactReceptionDot.Fill=new Microsoft.UI.Xaml.Media.SolidColorBrush(fault?Microsoft.UI.ColorHelper.FromArgb(255,180,112,20):confirmed?Microsoft.UI.ColorHelper.FromArgb(255,0,134,93):Microsoft.UI.ColorHelper.FromArgb(255,138,148,158));
    }
}
