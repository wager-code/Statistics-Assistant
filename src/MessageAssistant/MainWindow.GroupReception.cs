using System.Diagnostics;
using System.Text.Json;
using MessageAssistant.Core;
using MessageAssistant.Receiving;
using Microsoft.UI.Xaml;

namespace MessageAssistant;
public sealed partial class MainWindow
{
    private readonly DispatcherTimer captureTimer=new(){Interval=TimeSpan.FromSeconds(2)};
    private readonly DispatcherTimer captureRefresh=new(){Interval=TimeSpan.FromMilliseconds(250)};
    private readonly DateTimeOffset captureAppStarted=DateTimeOffset.UtcNow;
    private GroupMonitorPlan? capturePlan;
    private ConfiguredGroupControl? captureControl;
    private CancellationTokenSource? captureCancellation;
    private Task? captureRun;
    private bool captureClosed,capturePolling,captureEnabled,captureConnected;
    private int capturePid,blockedCapturePid;
    private long savedNativeMessages,duplicateNativeMessages;
    private DateTimeOffset? captureLastSavedAt;
    private string captureState="尚未连接";
    private void InitializeGroupReception(bool enabled)
    {
        captureEnabled=enabled&&_store!=null;
        MonitorPage.ConfigurationChanged+=()=>{blockedCapturePid=0;ReconcileCapture();_ = PollCaptureAsync();};
        captureTimer.Tick+=async(_,_)=>await PollCaptureAsync();
        captureRefresh.Tick+=async(_,_)=>{captureRefresh.Stop();if(captureClosed)return;UpdateCounts();if(_page=="overview")await RefreshOverviewAsync();else if(_page=="audit")await AuditPage.RefreshForDataAsync();else if(IsMessagePage)RefreshMessages();};
        Closed+=(_,_)=>ShutdownGroupReception();
        if(captureEnabled){try{Store.SaveAutoReceiveConfiguredGroups(true);capturePlan=new(captureAppStarted);capturePlan.Reconcile(Store.MonitorTargets(),true,DateTimeOffset.UtcNow);}catch(Exception ex){capturePlan=null;SetCaptureState("监控配置未就绪："+SafeReceiveError(ex),[],ReceptionPhase.Faulted);}captureTimer.Start();_ = PollCaptureAsync();}else SetCaptureState("验收窗口：自动接收关闭",[],ReceptionPhase.Diagnostic);
    }
    private void ReconcileCapture()
    {
        if(!captureEnabled||captureClosed||capturePlan is null)return;
        try{
            var previous=capturePlan.Current;var next=capturePlan.Reconcile(Store.MonitorTargets(),Store.AutoReceiveConfiguredGroups(),DateTimeOffset.UtcNow);
            if(!ReferenceEquals(previous,next)){captureConnected=false;captureControl?.Update(next);SetCaptureState(captureControl is null?"群开关已保存，等待接收连接":next.Groups.Length==0?"正在停止接收并恢复入口":"正在应用群监控开关",[],next.Groups.Length==0?ReceptionPhase.Stopping:ReceptionPhase.Connecting);if(next.Groups.Length==0)captureControl?.Stop();}
        }catch(Exception ex){captureControl?.Stop();SetCaptureState("配置未能应用："+SafeReceiveError(ex),[],ReceptionPhase.Faulted);}
    }
    private async Task PollCaptureAsync()
    {
        if(capturePolling||captureClosed||!captureEnabled)return;capturePolling=true;
        try{
            if(!Store.AutoReceiveConfiguredGroups()){SetCaptureState("正在处理本地数据，接收暂时暂停。",[],ReceptionPhase.Disabled);return;}
            var client=await Task.Run(()=>{var ids=new List<(int Pid,long Started)>();foreach(var process in Process.GetProcessesByName("Weixin"))using(process){if(process.Modules.Cast<ProcessModule>().Any(m=>m.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase)))ids.Add((process.Id,process.StartTime.ToUniversalTime().Ticks));}return ids.Count==1?ids[0]:(0,0L);});
            int pid=client.Item1;
            if(captureClosed)return;if(pid==0){SetCaptureState("未找到唯一微信主进程；微信启动后自动尝试连接。",[],ReceptionPhase.WaitingClient);return;}
            if(!Store.AutoReceiveConfiguredGroups())return; // Restore may have paused us while process inspection awaited.
            _ = MonitorPage.ObserveClientAsync(pid,client.Item2);
            if(captureRun is{IsCompleted:false}){ReconcileCapture();return;}
            var targets=Store.MonitorTargets();if(!targets.Any(x=>x.Kind==ConversationKind.Group&&x.IsEnabled&&x.Source!="Synthetic")){SetCaptureState("在监控群页面选择需要接收的群，选择后自动连接。",[],ReceptionPhase.NoGroups);return;}
            if(blockedCapturePid==pid)return;
            captureRun=RunConfiguredCaptureAsync(pid);
        }catch(Exception ex){SetCaptureState("接收检查未完成："+SafeReceiveError(ex),[],ReceptionPhase.Faulted);}
        finally{capturePolling=false;}
    }
    private async Task RunConfiguredCaptureAsync(int pid)
    {
        var current=new CancellationTokenSource();captureCancellation=current;capturePid=pid;
        var plan=capturePlan??new GroupMonitorPlan(DateTimeOffset.UtcNow);
        capturePlan=plan;
        var control=new ConfiguredGroupControl();captureControl=control;ReceivePage.SetContinuousReceiverBusy(true);SetCaptureState("正在核对微信版本、签名和接收入口",[],ReceptionPhase.Connecting);
        try{
            plan.Reconcile(Store.MonitorTargets(),Store.AutoReceiveConfiguredGroups(),DateTimeOffset.UtcNow);
            if(plan.Current.Groups.Length==0){SetCaptureState("未开启群或自动接收已关闭",[],ReceptionPhase.Disabled);return;}
            await ConfiguredGroupMonitorRunner.RunAsync(Path.Combine(AppContext.BaseDirectory,"group-receiver"),pid,plan,control,frame=>{CommitConfiguredFrame(plan,frame);return Task.CompletedTask;},notice=>{
                if(captureClosed||captureCancellation!=current)return;
                if(notice.Stage is "GroupMonitorStarted" or "GroupMonitorUpdated"){
                    if(notice.Revision==plan.Current.Revision){captureConnected=true;SetCaptureState($"正在接收 {plan.Current.Groups.Length} 个已开启群 · 本次已保存 {savedNativeMessages} 条",plan.Current.Groups.Select(x=>x.RoomId).ToArray());}
                }else if(notice.Stage=="GroupMonitorCompleted")SetCaptureState(notice.Reason??"接收已停止，入口已恢复",[],notice.Reason is null?ReceptionPhase.Stopped:ReceptionPhase.Faulted);
            },current.Token);
        }catch(OperationCanceledException){if(!captureClosed)SetCaptureState("接收已取消，等待重新连接",[],ReceptionPhase.Stopped);}
        catch(Exception ex){blockedCapturePid=pid;if(!captureClosed)SetCaptureState("接收已停止："+SafeReceiveError(ex)+"；处理提示后点击重试连接",[],ReceptionPhase.Faulted);}
        finally{plan.Close();current.Dispose();if(captureCancellation==current){captureCancellation=null;captureControl=null;capturePlan=null;captureConnected=false;ReceivePage.SetContinuousReceiverBusy(false);}}
    }
    private NativeSubmitResult CommitConfiguredFrame(GroupMonitorPlan plan,IdentityPreviewFrame frame)
    {
        if(captureClosed||plan.Inspect(frame,DateTimeOffset.UtcNow)!=IdentityDecision.Candidate)return new(NativeSubmitDecision.NotAuthorized);
        var grant=plan.Current.Groups.Single(x=>x.RoomId==frame.RoomId);
        var result=Service.SubmitNative(new(frame.Session,frame.RoomId,frame.Epoch,frame.ServerId,frame.SentUnix,frame.HasBits,frame.RawText,DateTimeOffset.UtcNow),new(plan.Current.Session,frame.RoomId,grant.Epoch,grant.SinceUnix));
        if(result.Decision==NativeSubmitDecision.Added){savedNativeMessages++;captureLastSavedAt=DateTimeOffset.Now;if(!captureRefresh.IsEnabled)captureRefresh.Start();}
        else if(result.Decision is NativeSubmitDecision.Duplicate or NativeSubmitDecision.DeletedReplay)duplicateNativeMessages++;
        if(captureConnected)SetCaptureState($"正在接收 {plan.Current.Groups.Length} 个已开启群 · 本次已保存 {savedNativeMessages} 条 · 重复 {duplicateNativeMessages} 次",plan.Current.Groups.Select(x=>x.RoomId).ToArray());
        return result;
    }
    private void SetCaptureState(string state,string[] active,ReceptionPhase phase=ReceptionPhase.Receiving)
    {
        captureState=state;MonitorPage.SetRuntimeState(state,active);LiveReceptionText.Text=state;
        var snapshot=new ReceptionStatus(phase,state,active.Length,savedNativeMessages,duplicateNativeMessages,captureLastSavedAt);
        CaptureTitle.Text=snapshot.Title;CaptureDetail.Text=snapshot.Detail;CaptureCounts.Text=snapshot.Counts;
        CaptureRetryButton.IsEnabled=captureEnabled&&snapshot.CanRetry;
        CaptureRetryButton.Visibility=CaptureRetryButton.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        if(_store is null)return;
        // Counts and lifecycle only: never put message bodies, IDs, senders or recognized fields in logs.
        try{File.WriteAllText(Path.Combine(Path.GetDirectoryName(Store.DatabasePath)!,"receiver-status.json"),JsonSerializer.Serialize(new{At=DateTimeOffset.Now,Phase=phase.ToString(),State=state,ActiveGroups=active.Length,Saved=savedNativeMessages,Duplicates=duplicateNativeMessages,LastSavedAt=captureLastSavedAt,ProcessId=capturePid,Enabled=captureEnabled}));}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
    }
    private async void RetryCaptureClick(object sender,RoutedEventArgs e){if(!captureEnabled||captureRun is{IsCompleted:false})return;blockedCapturePid=0;await PollCaptureAsync();}
    private async Task StopForDataRestoreAsync()
    {
        Store.SaveAutoReceiveConfiguredGroups(false);MonitorPage.Configure(Store);ReconcileCapture();captureControl?.Stop();
        if(captureRun is{IsCompleted:false})await captureRun.WaitAsync(TimeSpan.FromSeconds(10));
        if(captureRun is{IsCompleted:false})throw new InvalidOperationException("接收尚未停止，不能恢复数据库。");
        capturePlan?.Close();capturePlan=null;captureRefresh.Stop();
        SetCaptureState("自动接收已关闭，可安全核对恢复后的群配置。",[],ReceptionPhase.Disabled);
    }
    private static string SafeReceiveError(Exception ex)=>ex is InvalidOperationException or InvalidDataException or ArgumentException?ex.Message:$"错误码0x{ex.HResult:X8}";
    private void ShutdownGroupReception(){captureClosed=true;captureTimer.Stop();captureRefresh.Stop();capturePlan?.Close();captureControl?.Stop();captureCancellation?.Cancel();}
}
