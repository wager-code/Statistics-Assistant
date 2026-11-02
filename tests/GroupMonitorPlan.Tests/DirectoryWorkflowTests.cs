using MessageAssistant.Core;
using MessageAssistant.Receiving;

internal static class DirectoryWorkflowTests
{
    public static async Task<int> RunAsync()
    {
        int checks=0;void Check(bool value){if(!value)throw new InvalidOperationException("Directory snapshot workflow check failed");checks++;}
        var clock=DateTimeOffset.FromUnixTimeSeconds(3000);var clients=new Clients();
        GroupDirectoryReport Result(int count,bool restored=true)=>new(true,0,1,(ulong)count,0,0,false,restored,restored);
        var idleReport=new GroupDirectoryReport(true,4,0,0,0,0,false,true,true);
        bool idleRejected=false;try{idleReport.EnsureEnumerationCompleted(true,false);}catch(GroupDirectoryIdleException){idleRejected=true;}Check(idleRejected);
        foreach(var untrusted in new[]{idleReport with{Started=false},idleReport with{ExitCode=1},idleReport with{EntryRestored=false},idleReport with{Drained=false},idleReport with{Groups=1},idleReport with{Invalid=1},idleReport with{Dropped=1},idleReport with{Truncated=true},idleReport with{FromCache=true}}){
            bool failed=false;try{untrusted.EnsureEnumerationCompleted(true,false);}catch(GroupDirectoryIdleException){throw new InvalidOperationException("Unconfirmed observer must not be scheduled again");}catch(InvalidOperationException){failed=true;}Check(failed);
        }
        bool incompleteRejected=false;try{idleReport.EnsureEnumerationCompleted(false,false);}catch(GroupDirectoryIdleException){throw new InvalidOperationException("Missing completion is not idle");}catch(InvalidOperationException){incompleteRejected=true;}Check(incompleteRejected);
        GroupDirectoryCoordinator Flow(Data data)=>new(data,clients,()=>clock){ReadDirectory=null!,ReadNames=(pid,ids,token)=>Task.FromResult(new GroupNamesReport(true,ids.Length,new Dictionary<string,string>(),1,true,true))};
        var data=new Data();var flow=Flow(data);Action<GroupDirectoryEntry>? late=null;
        flow.ReadDirectory=(pid,recent,row,status,token)=>{late=row;row(new("one@chatroom","Fresh"));row(new("one@chatroom",""));return Task.FromResult(Result(1));};
        await flow.ObserveClientAsync(new(42,100));Check(data.Items.Count==1&&data.Items[0].DisplayName=="Fresh");
        Check(flow.WasSeenThisRound("one@chatroom")&&flow.NameWasReadThisRound("one@chatroom")&&flow.State.CurrentGroups==1&&flow.State.Phase==DirectoryRefreshPhase.Completed);
        late!(new("late@chatroom","Late"));Check(data.Items.Count==1);
        clients.Available=false;await flow.RefreshAsync();Check(data.Items.Count==1&&!flow.WasSeenThisRound("one@chatroom")&&flow.State.Phase==DirectoryRefreshPhase.Failed);clients.Available=true;
        flow.ReadDirectory=(pid,recent,row,status,token)=>{row(new("discard@chatroom","Staged"));return Task.FromResult(Result(1,false));};
        await flow.RefreshAsync();Check(data.Items.Count==1&&!flow.WasSeenThisRound("one@chatroom")&&flow.State.Phase==DirectoryRefreshPhase.Failed);
        flow.ReadDirectory=(pid,recent,row,status,token)=>{row(new("discard@chatroom","Staged"));return Task.FromResult(Result(2));};
        await flow.RefreshAsync();Check(data.Items.Count==1&&flow.State.Phase==DirectoryRefreshPhase.Failed);
        flow.ReadDirectory=(pid,recent,row,status,token)=>{row(new("cache@chatroom","Cached"));return Task.FromResult(Result(1) with{FromCache=true});};
        await flow.RefreshAsync();Check(data.Items.Count==1&&!flow.WasSeenThisRound("cache@chatroom")&&!flow.NameWasReadThisRound("cache@chatroom")&&!data.Items.Any(x=>x.TargetId=="cache@chatroom"));
        flow.ReadDirectory=(pid,recent,row,status,token)=>Task.FromResult(Result(0));
        await flow.RefreshAsync();Check(data.Items.Count==1&&flow.State.Phase==DirectoryRefreshPhase.Partial);
        flow.Shutdown();

        var timeoutData=new Data();var timed=Flow(timeoutData);timed.StageTimeout=TimeSpan.FromMilliseconds(60);
        timed.ReadDirectory=async(pid,recent,row,status,token)=>{row(new("timeout@chatroom","Not committed"));await Task.Delay(Timeout.Infinite,token);throw new Exception("unreachable");};
        await timed.RefreshAsync();Check(timeoutData.Items.Count==0&&timed.State.Phase==DirectoryRefreshPhase.TimedOut&&!timed.State.IsBusy);
        timed.ReadDirectory=(pid,recent,row,status,token)=>{row(new("retry@chatroom","Retried"));return Task.FromResult(Result(1));};
        await timed.RefreshAsync();Check(timeoutData.Items.Count==1&&timed.WasSeenThisRound("retry@chatroom")&&timed.State.Phase==DirectoryRefreshPhase.Completed);timed.Shutdown();

        var cancelData=new Data();var cancelled=Flow(cancelData);var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cancelled.ReadDirectory=async(pid,recent,row,status,token)=>{row(new("cancel@chatroom","Not committed"));entered.TrySetResult();await Task.Delay(Timeout.Infinite,token);throw new Exception("unreachable");};
        var waiting=cancelled.RefreshAsync();await entered.Task;Check(cancelData.Items.Count==0&&cancelled.State.StagedGroups==1);cancelled.Cancel();await waiting;
        Check(cancelData.Items.Count==0&&cancelled.State.Phase==DirectoryRefreshPhase.Cancelled&&!cancelled.State.IsBusy&&cancelled.State.NextAttemptAt is null);cancelled.Shutdown();

        var namesData=new Data();var names=Flow(namesData);var namesEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        names.ReadDirectory=(pid,recent,row,status,token)=>{row(new("accepted@chatroom",""));return Task.FromResult(Result(1));};
        names.ReadNames=async(pid,ids,token)=>{namesEntered.TrySetResult();await Task.Delay(Timeout.Infinite,token);throw new Exception("unreachable");};
        var naming=names.RefreshAsync();await namesEntered.Task;Check(namesData.Items.Count==1&&names.WasSeenThisRound("accepted@chatroom"));names.Cancel();await naming;
        Check(namesData.Items.Count==1&&!names.NameWasReadThisRound("accepted@chatroom")&&names.State.Phase==DirectoryRefreshPhase.Cancelled&&names.State.NextAttemptAt is null);names.Shutdown();

        bool account=true;var lostData=new Data();var lost=Flow(lostData);lost.GrantIsCurrent=()=>account;
        lost.ReadDirectory=(pid,recent,row,status,token)=>{row(new("lost@chatroom","Not committed"));account=false;return Task.FromResult(Result(1));};
        await lost.RefreshAsync();Check(lostData.Items.Count==0&&lost.State.Phase==DirectoryRefreshPhase.Unconfirmed);lost.Shutdown();

        bool nameGrant=true;var nameLossData=new Data();var nameLoss=Flow(nameLossData);nameLoss.GrantIsCurrent=()=>nameGrant;
        nameLoss.ReadDirectory=(pid,recent,row,status,token)=>{row(new("before_name_loss@chatroom",""));return Task.FromResult(Result(1));};
        nameLoss.ReadNames=(pid,ids,token)=>{nameGrant=false;return Task.FromResult(new GroupNamesReport(true,ids.Length,new Dictionary<string,string>{{ids[0],"Must not apply"}},1,true,true));};
        await nameLoss.RefreshAsync();Check(nameLossData.Items.Count==1&&nameLossData.Items[0].DisplayName==""&&nameLoss.State.CurrentGroups==0&&nameLoss.State.CurrentNames==0&&nameLoss.State.Phase==DirectoryRefreshPhase.Unconfirmed&&!nameLoss.WasSeenThisRound("before_name_loss@chatroom"));nameLoss.Shutdown();

        var delayedData=new Data();var delayed=Flow(delayedData);delayed.StageTimeout=TimeSpan.FromMilliseconds(60);
        delayed.ReadDirectory=async(pid,recent,row,status,token)=>{row(new("delayed@chatroom","Expired"));var elapsed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);using var signal=token.Register(()=>elapsed.TrySetResult());await elapsed.Task;return Result(1);};
        await delayed.RefreshAsync();Check(delayedData.Items.Count==0&&delayed.State.Phase==DirectoryRefreshPhase.TimedOut);delayed.Shutdown();
        string cache=Path.Combine(Path.GetTempPath(),"DirectoryScopeFixture-"+Guid.NewGuid().ToString("N")+".json");
        try{
            var ownerKey=AccountKey.FromStableIdentity("wxid_directory_synthetic_a");var other=AccountKey.FromStableIdentity("wxid_directory_synthetic_b");
            foreach(string owner in new[]{"",other.Value}){
                File.WriteAllText(cache,System.Text.Json.JsonSerializer.Serialize(new{ClientPid=0,ClientStartTicks=0,AccountWorkspace=owner,Groups=Array.Empty<object>()}));
                bool rejected=false;try{SessionDirectoryCache.Read(cache,ownerKey);}catch(Exception ex)when(ex is InvalidDataException or ArgumentException){rejected=ex.Message.Contains("账号");}Check(rejected);
            }
        }finally{string resolved=Path.GetFullPath(cache),temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;if(!resolved.StartsWith(temp,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(resolved).StartsWith("DirectoryScopeFixture-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe cache fixture path");if(File.Exists(resolved))File.Delete(resolved);}
        // Regression: 69 saved groups must never become the name-query scope
        // after a fresh account reports only two groups.
        var oldData=new Data();for(int i=0;i<69;i++)oldData.Items.Add(new(ConversationKind.Group,$"old_{i}@chatroom","旧账号群",i==0?MonitorPreference.Enabled:MonitorPreference.Closed,"LoginSessionIds"));
        var oldSnapshot=oldData.Items.ToArray();var scoped=Flow(oldData);int nameQueries=0;
        scoped.ReadDirectory=(pid,recent,row,status,token)=>{row(new("current_one@chatroom",""));row(new("current_two@chatroom",""));return Task.FromResult(Result(2));};
        scoped.ReadNames=(pid,ids,token)=>{nameQueries++;Check(ids.SequenceEqual(new[]{"current_one@chatroom","current_two@chatroom"}));return Task.FromResult(new GroupNamesReport(true,2,new Dictionary<string,string>{{ids[0],"当前群一"},{ids[1],"当前群二"}},1,true,true));};
        await scoped.RefreshAsync();Check(nameQueries==1&&scoped.State.CurrentGroups==2&&scoped.State.CurrentNames==2);Check(oldSnapshot.All(x=>oldData.Items.Single(y=>y.Key==x.Key)==x));
        Check(oldData.Items.Where(x=>x.TargetId.StartsWith("current_",StringComparison.Ordinal)).All(x=>!x.IsEnabled));
        scoped.ReadDirectory=(pid,recent,row,status,token)=>Task.FromResult(Result(0));await scoped.RefreshAsync();Check(nameQueries==1&&scoped.State.CurrentGroups==0&&scoped.State.CurrentNames==0);
        scoped.ReadDirectory=(pid,recent,row,status,token)=>{row(new("cached_only@chatroom",""));return Task.FromResult(Result(1) with{FromCache=true});};await scoped.RefreshAsync();Check(nameQueries==1&&!scoped.WasSeenThisRound("cached_only@chatroom")&&!oldData.Items.Any(x=>x.TargetId=="cached_only@chatroom"));
        scoped.Shutdown();
        var enumeratedData=new Data();var enumerated=Flow(enumeratedData);bool duplicateQuery=false;
        enumerated.ReadDirectory=(pid,recent,row,status,token)=>{row(new("one@chatroom","群一","ContactGroupEnumeration"));row(new("two@chatroom","群二","ContactGroupEnumeration"));return Task.FromResult(Result(2));};
        enumerated.ReadNames=(pid,ids,token)=>{duplicateQuery=true;throw new Exception("Enumeration must not repeat its two-column query");};
        await enumerated.RefreshAsync();Check(!duplicateQuery&&enumerated.State.CurrentGroups==2&&enumerated.State.CurrentNames==2&&enumerated.State.Phase==DirectoryRefreshPhase.Completed);
        Check(enumeratedData.Items.All(x=>!x.IsEnabled)&&enumeratedData.Items.Select(x=>x.DisplayName).SequenceEqual(new[]{"群一","群二"}));
        enumerated.ReadDirectory=(pid,recent,row,status,token)=>{row(new("one@chatroom","群一","ContactGroupEnumeration"));return Task.FromResult(Result(1) with{Truncated=true});};
        await enumerated.RefreshAsync();Check(enumerated.State.Phase==DirectoryRefreshPhase.Partial&&enumerated.State.Status.Contains("截断")&&!duplicateQuery);enumerated.Shutdown();

        // Account-owned saved names stay visible while the native connection is
        // idle. Two-second polling must not reinstall the observer continuously.
        var cachedData=new Data();var savedAt=clock-TimeSpan.FromDays(1);
        cachedData.Items.Add(new(ConversationKind.Group,"cached@chatroom","已保存群",MonitorPreference.Enabled){LocalAlias="工作群",DirectorySeenAt=savedAt});
        var retry=Flow(cachedData);int attempts=0;
        retry.ReadDirectory=(pid,recent,row,status,token)=>{attempts++;throw new GroupDirectoryIdleException();};
        Check(retry.State.LastSuccessfulAt==savedAt);
        await retry.ObserveClientAsync(new(42,100));Check(attempts==1&&retry.State.Phase==DirectoryRefreshPhase.WaitingForActivity&&retry.State.NextAttemptAt==clock+TimeSpan.FromMinutes(1));
        var cachedRow=cachedData.Items.Single();Check(cachedRow.IsEnabled&&cachedRow.DisplayName=="已保存群"&&cachedRow.LocalAlias=="工作群"&&retry.State.LastSuccessfulAt==savedAt&&!retry.WasSeenThisRound(cachedRow.TargetId));
        clock+=TimeSpan.FromSeconds(59);await retry.ObserveClientAsync(new(42,100));Check(attempts==1);
        clock+=TimeSpan.FromSeconds(1);await retry.ObserveClientAsync(new(42,100));Check(attempts==2&&retry.State.NextAttemptAt==clock+TimeSpan.FromMinutes(5));
        clock+=TimeSpan.FromMinutes(5);await retry.ObserveClientAsync(new(42,100));Check(attempts==3&&retry.State.NextAttemptAt==clock+TimeSpan.FromMinutes(15));
        clock+=TimeSpan.FromMinutes(15);await retry.ObserveClientAsync(new(42,100));Check(attempts==4&&retry.State.NextAttemptAt is null);
        clock+=TimeSpan.FromDays(1);await retry.ObserveClientAsync(new(42,100));Check(attempts==4&&cachedData.Items.Single()==cachedRow);
        await retry.RefreshAsync();Check(attempts==5&&retry.State.NextAttemptAt==clock+TimeSpan.FromMinutes(1));
        retry.ReadDirectory=(pid,recent,row,status,token)=>{attempts++;row(new("new@chatroom","新群","ContactGroupEnumeration"));return Task.FromResult(Result(1));};
        clock+=TimeSpan.FromMinutes(1);await retry.ObserveClientAsync(new(42,100));Check(attempts==6&&retry.State.LastSuccessfulAt==clock&&retry.State.NextAttemptAt==clock+TimeSpan.FromMinutes(15)&&!cachedData.Items.Single(x=>x.TargetId=="new@chatroom").IsEnabled);
        clock+=TimeSpan.FromMinutes(14);await retry.ObserveClientAsync(new(42,100));Check(attempts==6);
        clock+=TimeSpan.FromMinutes(1);await retry.ObserveClientAsync(new(42,100));Check(attempts==7);
        retry.ReadDirectory=(pid,recent,row,status,token)=>{attempts++;throw new InvalidDataException("Untrusted reader");};
        clock+=TimeSpan.FromMinutes(15);await retry.ObserveClientAsync(new(42,100));Check(attempts==8&&retry.State.Phase==DirectoryRefreshPhase.Failed&&retry.State.NextAttemptAt is null);
        clock+=TimeSpan.FromHours(1);await retry.ObserveClientAsync(new(42,100));Check(attempts==8);
        await retry.ObserveClientAsync(new(43,200));Check(attempts==9);retry.Shutdown();
        return checks;
    }
    private sealed class Clients : IWeChatProcessLocator {public bool Available=true;public Task<WeChatProcess?> FindAsync(CancellationToken token=default)=>Task.FromResult<WeChatProcess?>(Available?new(42,100):null);}
    private sealed class Data : IGroupDirectoryData
    {
        public List<MonitorTarget> Items=[];
        public MonitorTarget[] MonitorTargets()=>Items.ToArray();
        public MonitorTarget ObserveGroup(string room,string name,string source="ClientContactObservation"){var value=new MonitorTarget(ConversationKind.Group,room,name,Source:source);Items.Add(value);return value;}
        public int ApplyGroupDirectory(IReadOnlyList<DirectoryGroup> groups,DateTimeOffset? observedAt){foreach(var group in groups){var before=Items.SingleOrDefault(x=>x.TargetId==group.RoomId);Items.RemoveAll(x=>x.TargetId==group.RoomId);Items.Add((before??new(ConversationKind.Group,group.RoomId,"")) with{DisplayName=string.IsNullOrWhiteSpace(group.Name)?before?.DisplayName??"":group.Name,DirectorySeenAt=observedAt});}return groups.Count;}
        public int MergeKnownGroupNames(IReadOnlyDictionary<string,string> names,DateTimeOffset? observedAt=null)=>0;
    }
}
