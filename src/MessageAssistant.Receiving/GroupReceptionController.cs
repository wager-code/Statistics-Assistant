using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

public sealed record ReceptionUpdate(ReceptionStatus Status,IReadOnlyList<string> ActiveRooms,int ClientPid,bool Enabled);

// Serialized by the caller's synchronization context. Timers, controls and
// rendering belong to the host; authorization, transport and commits live here.
public sealed class GroupReceptionController
{
    private readonly IGroupReceptionData data;
    private readonly IWeChatProcessLocator clients;
    private readonly IGroupReceiverTransport transport;
    private readonly Func<DateTimeOffset> clock;
    private readonly Func<bool> grantIsCurrent;
    private readonly DateTimeOffset started;
    private GroupMonitorPlan? plan;
    private ConfiguredGroupControl? control;
    private CancellationTokenSource? cancellation;
    private Task? run;
    private Exception? runFailure;
    private bool closed,polling,connected,initialized;
    private int clientPid,blockedPid;
    public bool Enabled {get;}
    public bool IsRunning=>run is{IsCompleted:false};
    public bool IsClosed=>closed;
    public long Saved {get;private set;}
    public long Duplicates {get;private set;}
    public DateTimeOffset? LastSavedAt {get;private set;}
    public event Action<ReceptionUpdate>? StatusChanged;
    public event Action<WeChatProcess>? ClientObserved;
    public event Action<bool>? BusyChanged;
    public event Action? MessagesChanged;
    public GroupReceptionController(IGroupReceptionData data,IWeChatProcessLocator clients,IGroupReceiverTransport transport,bool enabled,Func<DateTimeOffset>? clock=null,Func<bool>? grantIsCurrent=null)
    {this.data=data;this.clients=clients;this.transport=transport;Enabled=enabled;this.clock=clock??(()=>DateTimeOffset.UtcNow);this.grantIsCurrent=grantIsCurrent??(()=>true);started=this.clock();}
    public void Initialize()
    {
        if(initialized)return;initialized=true;
        if(!Enabled){Publish("验收窗口：自动接收关闭",[],ReceptionPhase.Diagnostic);return;}
        try{data.SaveAutoReceiveConfiguredGroups(true);plan=new(started,ConversationReceptionProfile.PrivateRuntimeValidated);plan.Reconcile(data.MonitorTargets(),true,clock());}
        catch(Exception ex){plan=null;Publish("监控配置未就绪："+MonitoringError.Describe(ex),[],ReceptionPhase.Faulted);}
    }
    public void ConfigurationChanged(){blockedPid=0;Reconcile();}
    public void Reconcile()
    {
        if(!Enabled||closed||plan is null)return;
        try{
            if(!grantIsCurrent()){plan?.Close();control?.Stop();Publish("当前账号授权已失效，接收正在停止。",[],ReceptionPhase.Stopping);return;}
            var previous=plan.Current;var next=plan.Reconcile(data.MonitorTargets(),data.AutoReceiveConfiguredGroups(),clock());
            if(ReferenceEquals(previous,next))return;
            connected=false;control?.Update(next);
            Publish(control is null?"群开关已保存，等待接收连接":next.Groups.Length==0?"正在停止接收并恢复入口":"正在应用群监控开关",[],next.Groups.Length==0?ReceptionPhase.Stopping:ReceptionPhase.Connecting);
            if(next.Groups.Length==0)control?.Stop();
        }catch(Exception ex){control?.Stop();Publish("配置未能应用："+MonitoringError.Describe(ex),[],ReceptionPhase.Faulted);}
    }
    public async Task PollAsync()
    {
        if(polling||closed||!Enabled)return;polling=true;
        try{
            if(!grantIsCurrent()){plan?.Close();control?.Stop();Publish("当前账号授权已失效，接收正在停止。",[],ReceptionPhase.Stopping);return;}
            if(!data.AutoReceiveConfiguredGroups()){Publish("正在处理本地数据，接收暂时暂停。",[],ReceptionPhase.Disabled);return;}
            var client=await clients.FindAsync();
            if(closed)return;
            if(client is null){Publish("未找到唯一微信主进程；微信启动后自动尝试连接。",[],ReceptionPhase.WaitingClient);return;}
            if(!data.AutoReceiveConfiguredGroups()||!grantIsCurrent())return;
            ClientObserved?.Invoke(client);
            if(IsRunning){Reconcile();return;}
            if(!data.MonitorTargets().Any(x=>(x.Kind==ConversationKind.Group||ConversationReceptionProfile.PrivateRuntimeValidated&&x.Kind==ConversationKind.Direct)&&x.IsEnabled&&x.Source!="Synthetic")){Publish("在监控群页面选择需要接收的群；私聊代码仍待接入验收。",[],ReceptionPhase.NoGroups);return;}
            if(blockedPid==client.Pid)return;
            run=RunAsync(client.Pid);
        }catch(Exception ex){Publish("接收检查未完成："+MonitoringError.Describe(ex),[],ReceptionPhase.Faulted);}
        finally{polling=false;}
    }
    private async Task RunAsync(int pid)
    {
        var current=new CancellationTokenSource();cancellation=current;clientPid=pid;runFailure=null;
        var active=plan??new GroupMonitorPlan(clock(),ConversationReceptionProfile.PrivateRuntimeValidated);plan=active;
        var commands=new ConfiguredGroupControl();control=commands;BusyChanged?.Invoke(true);Publish("正在核对微信版本、签名和接收入口",[],ReceptionPhase.Connecting);
        try{
            if(!grantIsCurrent())return;
            active.Reconcile(data.MonitorTargets(),data.AutoReceiveConfiguredGroups(),clock());
            if(active.Current.Groups.Length==0){Publish("未开启群或自动接收已关闭",[],ReceptionPhase.Disabled);return;}
            await transport.RunAsync(pid,active,commands,frame=>{AcceptFrame(active,frame);return Task.CompletedTask;},notice=>{
                if(closed||cancellation!=current)return;
                if(notice.Stage is "GroupMonitorStarted" or "GroupMonitorUpdated"){
                    if(notice.Revision==active.Current.Revision){connected=true;Publish($"正在接收 {active.Current.Groups.Length} 个已开启群 · 本次已保存 {Saved} 条",active.Current.Groups.Select(x=>x.RoomId).ToArray());}
                }else if(notice.Stage=="GroupMonitorCompleted")Publish(notice.Reason??"接收已停止，入口已恢复",[],notice.Reason is null?ReceptionPhase.Stopped:ReceptionPhase.Faulted);
            },current.Token);
        }catch(OperationCanceledException ex){runFailure=ex;if(!closed)Publish("接收已取消，等待重新连接",[],ReceptionPhase.Stopped);}
        catch(Exception ex){runFailure=ex;blockedPid=pid;if(!closed)Publish("接收已停止："+MonitoringError.Describe(ex)+"；处理提示后点击重试连接",[],ReceptionPhase.Faulted);}
        finally{active.Close();current.Dispose();if(cancellation==current){cancellation=null;control=null;plan=null;connected=false;BusyChanged?.Invoke(false);}}
    }
    public NativeSubmitResult AcceptFrame(GroupMonitorPlan active,IdentityPreviewFrame frame)
    {
        if(closed||!grantIsCurrent()||active.Inspect(frame,clock())!=IdentityDecision.Candidate)return new(NativeSubmitDecision.NotAuthorized);
        var grant=active.Current.Groups.Single(x=>x.RoomId==frame.RoomId);
        var result=data.SubmitNative(new NativeMessageInput(frame.Session,frame.RoomId,frame.Epoch,frame.ServerId,frame.SentUnix,frame.HasBits,frame.RawText,clock()){Kind=grant.Kind},new NativeCaptureScope(active.Current.Session,frame.RoomId,grant.Epoch,grant.SinceUnix){Kind=grant.Kind});
        if(result.Decision==NativeSubmitDecision.Added){Saved++;LastSavedAt=clock();MessagesChanged?.Invoke();}
        else if(result.Decision is NativeSubmitDecision.Duplicate or NativeSubmitDecision.DeletedReplay)Duplicates++;
        if(connected)Publish($"正在接收 {active.Current.Groups.Length} 个已开启群 · 本次已保存 {Saved} 条 · 重复 {Duplicates} 次",active.Current.Groups.Select(x=>x.RoomId).ToArray());
        return result;
    }
    public async Task RetryAsync(){if(!Enabled||IsRunning)return;blockedPid=0;await PollAsync();}
    public async Task PauseForRestoreAsync()
    {
        data.SaveAutoReceiveConfiguredGroups(false);Reconcile();control?.Stop();
        if(run is{IsCompleted:false})await run.WaitAsync(TimeSpan.FromSeconds(10));
        if(IsRunning)throw new InvalidOperationException("接收尚未停止，不能恢复数据库。");
        plan?.Close();plan=null;Publish("自动接收已关闭，可安全核对恢复后的群配置。",[],ReceptionPhase.Disabled);
    }
    public void Shutdown(){closed=true;plan?.Close();control?.Stop();cancellation?.Cancel();}
    public async Task SuspendForAccountSwitchAsync()
    {
        closed=true;plan?.Close();control?.Stop();
        if(run is{IsCompleted:false})await run.WaitAsync(TimeSpan.FromSeconds(10));
        if(runFailure!=null)throw new InvalidOperationException("上一账号的接收未取得正常结束确认，不能切换接收范围。");
    }
    private void Publish(string detail,string[] rooms,ReceptionPhase phase=ReceptionPhase.Receiving)=>
        StatusChanged?.Invoke(new(new(phase,detail,rooms.Length,Saved,Duplicates,LastSavedAt),rooms,clientPid,Enabled));
}
