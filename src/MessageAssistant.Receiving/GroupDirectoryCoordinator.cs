using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

public enum DirectoryRefreshPhase { Idle,ReadingGroups,ReadingNames,Completed,Partial,Failed,Cancelled,TimedOut,Unconfirmed,WaitingForActivity }
public sealed record GroupDirectoryState(string Status,string Technical,bool IsBusy)
{
    public DirectoryRefreshPhase Phase {get;init;}
    public int StagedGroups {get;init;}
    public int CurrentGroups {get;init;}
    public int CurrentNames {get;init;}
    public DateTimeOffset? StartedAt {get;init;}
    public DateTimeOffset? FinishedAt {get;init;}
    public DateTimeOffset? LastSuccessfulAt {get;init;}
    public DateTimeOffset? NextAttemptAt {get;init;}
}

// Stage rows first. A completed, restored and account-matched observation is
// the only path to a transaction; cache imports never become live observations.
public sealed class GroupDirectoryCoordinator(IGroupDirectoryData data,IWeChatProcessLocator clients,Func<DateTimeOffset>? clock=null,AccountKey? account=null)
{
    private readonly AutomaticDirectoryPolicy automatic=new();
    private readonly Func<DateTimeOffset> now=clock??(()=>DateTimeOffset.UtcNow);
    private readonly HashSet<string> currentGroups=new(StringComparer.Ordinal),currentNames=new(StringComparer.Ordinal);
    private WeChatProcess? observed;
    private CancellationTokenSource? discovery;
    private bool closed;
    private TimeSpan stageTimeout=TimeSpan.FromSeconds(115);
    public TimeSpan StageTimeout {get=>stageTimeout;set{if(value<=TimeSpan.Zero||value>TimeSpan.FromMinutes(3))throw new ArgumentException("目录阶段限时需在0到3分钟之间。");stageTimeout=value;}}
    public GroupDirectoryState State {get;private set;}=new("登录后自动更新群信息，已保存的群名和开关会保留。","",false){LastSuccessfulAt=data.MonitorTargets().Where(x=>x.Kind==ConversationKind.Group).Select(x=>x.DirectorySeenAt).Max()};
    public event Action<GroupDirectoryState>? Changed;
    public event Action? RecordsChanged;
    public Func<bool> GrantIsCurrent {get;set;}=()=>true;
    public required Func<int,bool,Action<GroupDirectoryEntry>,Action<string>,CancellationToken,Task<GroupDirectoryReport>> ReadDirectory {get;set;}
    public required Func<int,string[],CancellationToken,Task<GroupNamesReport>> ReadNames {get;set;}
    public bool WasSeenThisRound(string room)=>!closed&&GrantIsCurrent()&&currentGroups.Contains(room);
    public bool NameWasReadThisRound(string room)=>!closed&&GrantIsCurrent()&&currentNames.Contains(room);
    public async Task RefreshAsync(bool recent=true)
    {
        if(closed||discovery!=null)return;
        if(!GrantIsCurrent()){InvalidateFreshness();Set(status:"当前账号尚未确认，本轮不读取或更新群目录。",phase:DirectoryRefreshPhase.Unconfirmed);return;}
        try{var client=await clients.FindAsync();if(closed)return;if(client is null)throw new InvalidOperationException("等待唯一微信主进程，登录后会自动尝试。");if(automatic.TryBegin(client.Pid,client.Started,discovery!=null,now(),manual:true))await ReadAsync(client,recent);}
        catch(Exception ex){InvalidateFreshness();Set(status:MonitoringError.Describe(ex),phase:DirectoryRefreshPhase.Failed);}
    }
    public Task ObserveClientAsync(WeChatProcess client)
    {
        if(closed)return Task.CompletedTask;
        if(!GrantIsCurrent()){discovery?.Cancel();InvalidateFreshness();Set(status:"当前账号尚未确认，本轮不读取或更新群目录。",phase:DirectoryRefreshPhase.Unconfirmed);return Task.CompletedTask;}
        if(observed!=null&&observed!=client)discovery?.Cancel();observed=client;
        return automatic.TryBegin(client.Pid,client.Started,discovery!=null,now())?ReadAsync(client,true):Task.CompletedTask;
    }
    private async Task ReadAsync(WeChatProcess client,bool recent)
    {
        if(closed||discovery!=null)return;
        if(!GrantIsCurrent()){Set(status:"当前账号尚未确认，本轮不读取或更新群目录。",phase:DirectoryRefreshPhase.Unconfirmed);return;}
        discovery=new();var current=discovery;
        currentGroups.Clear();currentNames.Clear();
        State=State with{Status="正在更新群信息，已保存的名称和开关继续保留…",Technical="",IsBusy=true,Phase=DirectoryRefreshPhase.ReadingGroups,StartedAt=now(),FinishedAt=null,StagedGroups=0,CurrentGroups=0,CurrentNames=0,NextAttemptAt=null};Publish();RecordsChanged?.Invoke();
        int pid=client.Pid;
        var staged=new Dictionary<string,GroupDirectoryEntry>(StringComparer.Ordinal);bool accepting=true,confirmed=false,safelyIdle=false;
        try{
            GroupDirectoryReport result;
            using(var budget=CancellationTokenSource.CreateLinkedTokenSource(current.Token)){
                budget.CancelAfter(StageTimeout);
                try{result=await ReadDirectory(pid,recent,row=>{
                    if(!accepting||discovery!=current||budget.IsCancellationRequested||!GrantIsCurrent())return;
                    MonitorTarget.Validate(new(ConversationKind.Group,row.RoomId,row.Name,Source:row.Source));
                    if(!staged.ContainsKey(row.RoomId)&&staged.Count>=512)throw new InvalidDataException("本轮目录超过512个群ID。");
                    if(staged.TryGetValue(row.RoomId,out var prior)&&string.IsNullOrWhiteSpace(row.Name))row=row with{Name=prior.Name};
                    staged[row.RoomId]=row;State=State with{StagedGroups=staged.Count};Publish();
                },text=>{if(accepting&&discovery==current)Set(technical:text);},budget.Token);budget.Token.ThrowIfCancellationRequested();}
                finally{accepting=false;}
            }
            current.Token.ThrowIfCancellationRequested();
            if(!GrantIsCurrent()){Set(status:"账号已变化，本轮目录结果不应用。",phase:DirectoryRefreshPhase.Unconfirmed);return;}
            Set(technical:$"调用 {result.Calls}，群记录 {result.Groups}，无效 {result.Invalid}，丢弃 {result.Dropped}，入口恢复 {result.EntryRestored}，排空 {result.Drained}，退出码 {result.ExitCode}。");
            if(!result.Started||result.ExitCode!=0||!result.EntryRestored||!result.Drained||result.Invalid!=0||result.Dropped!=0||result.Groups!=(ulong)staged.Count){Set(status:"本轮群信息未取得完整结束确认，未合并暂存结果；已有配置保留。",phase:DirectoryRefreshPhase.Failed);return;}
            // A native module cache can outlive a logout in the same process.
            // It has no verified account owner, so it must not enter this account's store.
            if(result.FromCache){Set(status:"本轮仅取得旧观察缓存，账号归属未确认；不合并或查询历史名单。",phase:DirectoryRefreshPhase.Partial);return;}
            data.ApplyGroupDirectory(staged.Values.ToArray(),now());
            confirmed=true;State=State with{LastSuccessfulAt=now()};
            currentGroups.UnionWith(staged.Keys);currentNames.UnionWith(staged.Values.Where(x=>!string.IsNullOrWhiteSpace(x.Name)).Select(x=>x.RoomId));
            State=State with{CurrentGroups=currentGroups.Count,CurrentNames=currentNames.Count};RecordsChanged?.Invoke();
            // Only IDs observed in this successfully completed live round may
            // be queried. Saved groups can belong to an unassigned/older account.
            var known=currentGroups.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            if(known.Length==0){Set(status:"本轮没有取得当前账号群信息；未查询历史群名单，原配置保留。",phase:DirectoryRefreshPhase.Partial);return;}
            if(staged.Values.All(x=>x.Source=="ContactGroupEnumeration")){
                // Enumeration already queried both permitted columns on the original
                // SQLite thread. Do not wait for another query of the same rows.
                bool partial=result.Truncated||currentNames.Count<known.Length;
                Set(status:$"本轮取得{known.Length}个群，名称{currentNames.Count}个；新发现群保持关闭。"+(result.Truncated?"已达512个群上限，名单已截断。":"完整名单覆盖仍待实测核对。"),phase:partial?DirectoryRefreshPhase.Partial:DirectoryRefreshPhase.Completed);return;
            }
            Set(status:$"本轮群信息{currentGroups.Count}个，正在补全{known.Length}个已发现群的名称…",phase:DirectoryRefreshPhase.ReadingNames);
            try{
                using var budget=CancellationTokenSource.CreateLinkedTokenSource(current.Token);budget.CancelAfter(StageTimeout);
                var names=await ReadNames(pid,known,budget.Token);budget.Token.ThrowIfCancellationRequested();current.Token.ThrowIfCancellationRequested();
                if(!GrantIsCurrent()){InvalidateFreshness();Set(status:"账号已变化，本轮群名不应用；当前仅显示已保存配置。",phase:DirectoryRefreshPhase.Unconfirmed);return;}
                if(!names.QueryExecuted||!names.EntryRestored||!names.Drained||names.KnownGroups!=known.Length||names.Names.Keys.Any(x=>!known.Contains(x,StringComparer.Ordinal)))throw new InvalidDataException("群名查询范围或恢复状态不一致，不应用结果。");
                data.MergeKnownGroupNames(names.Names,now());
                var existing=data.MonitorTargets().Select(x=>x.TargetId).ToHashSet(StringComparer.Ordinal);
                currentNames.UnionWith(names.Names.Keys.Where(existing.Contains));State=State with{CurrentNames=currentNames.Count};RecordsChanged?.Invoke();
                bool partial=result.Truncated||currentNames.Count<known.Length;
                Set(status:$"本轮群信息{currentGroups.Count}个，名称取得{currentNames.Count}/{known.Length}个；开关和备注保留。"+(partial?"其余仍显示已保存缓存，完整名单未确认。":"完整微信群名单仍未确认。"),phase:partial?DirectoryRefreshPhase.Partial:DirectoryRefreshPhase.Completed,technical:State.Technical+$" 群名步骤 {names.SqliteSteps}，入口恢复 {names.EntryRestored}，排空 {names.Drained}。");
            }catch(OperationCanceledException){throw;}
            catch(Exception ex){confirmed=false;Set(technical:State.Technical+" 群名补全："+MonitoringError.Describe(ex),status:"群ID已确认保存；本轮未完成群名补全，已有名称、开关和备注保留。",phase:DirectoryRefreshPhase.Partial);}
            if(result.Truncated)Set(status:State.Status+"单轮最多处理512个群。");
        }catch(GroupDirectoryIdleException){
            safelyIdle=true;Set(status:"微信暂未触发群信息更新，已保存的群名和开关保留。",phase:DirectoryRefreshPhase.WaitingForActivity);
        }catch(OperationCanceledException){
            confirmed=false;
            bool cancelled=current.IsCancellationRequested;
            Set(status:cancelled?"本轮刷新已取消；未确认结果丢弃，已保存配置保留。":"本阶段读取已超时；未确认结果丢弃，已保存配置保留。",phase:cancelled?DirectoryRefreshPhase.Cancelled:DirectoryRefreshPhase.TimedOut);
        }catch(Exception ex){confirmed=false;Set(technical:MonitoringError.Describe(ex),status:MonitoringError.Describe(ex).Contains("RestartRequired",StringComparison.Ordinal)?"微信仍加载旧版群目录组件，请正常退出微信后重新登录。本轮不复用旧群缓存。":"本轮刷新未完成，暂存结果不应用；已有配置保留。",phase:DirectoryRefreshPhase.Failed);}
        finally{accepting=false;current.Dispose();if(discovery==current){discovery=null;bool granted=!closed&&GrantIsCurrent();if(!granted){InvalidateFreshness();Set(status:"账号尚未确认，本轮读取已结束；当前仅显示已保存配置。",phase:DirectoryRefreshPhase.Unconfirmed);}automatic.Complete(client.Pid,client.Started,granted&&confirmed,granted&&safelyIdle,now());State=State with{FinishedAt=now(),NextAttemptAt=automatic.NextAttemptAt};Set(busy:false);}}
    }
    public void Cancel()=>discovery?.Cancel();
    public int ImportCurrentSessionDirectory(string path)
    {
        if(closed||discovery!=null)throw new InvalidOperationException("群信息读取仍在进行，请稍后导入诊断缓存。");
        if(!GrantIsCurrent())throw new InvalidOperationException("当前账号尚未确认，不能应用群缓存。");
        var rows=SessionDirectoryCache.Read(path,account);
        data.ApplyGroupDirectory(rows.Select(x=>new DirectoryGroup(x.RoomId,x.Name,"DiagnosticCache")).ToArray(),null);
        currentGroups.Clear();currentNames.Clear();RecordsChanged?.Invoke();Set(status:$"已载入{rows.Length}条诊断缓存；不能视作本轮获取或完整群名单。",phase:DirectoryRefreshPhase.Partial);return rows.Length;
    }
    public void Shutdown(){closed=true;Cancel();}
    private void InvalidateFreshness(){currentGroups.Clear();currentNames.Clear();State=State with{CurrentGroups=0,CurrentNames=0};if(!closed)RecordsChanged?.Invoke();}
    private void Publish(){if(!closed)Changed?.Invoke(State);}
    private void Set(string? status=null,string? technical=null,bool? busy=null,DirectoryRefreshPhase? phase=null){State=State with{Status=status??State.Status,Technical=technical??State.Technical,IsBusy=busy??State.IsBusy,Phase=phase??State.Phase};Publish();}
}
