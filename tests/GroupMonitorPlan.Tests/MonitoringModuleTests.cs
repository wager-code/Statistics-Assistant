using MessageAssistant.Core;
using MessageAssistant.Receiving;

internal static class MonitoringModuleTests
{
    public static async Task<int> RunAsync()
    {
        int checks=0;void Check(bool value){if(!value)throw new InvalidOperationException("Headless monitoring module check failed");checks++;}
        var now=DateTimeOffset.FromUnixTimeSeconds(2000);
        var data=new FixtureData();var clients=new FixtureClients();var transport=new FixtureTransport();
        var receiver=new GroupReceptionController(data,clients,transport,true,()=>now);
        ReceptionUpdate? state=null;receiver.StatusChanged+=x=>state=x;int changed=0;receiver.MessagesChanged+=()=>changed++;
        receiver.Initialize();Check(data.Auto);
        await receiver.PollAsync();Check(state?.Status.Phase==ReceptionPhase.WaitingClient&&transport.Calls==0);
        clients.Current=new(42,100);await receiver.PollAsync();Check(state?.Status.Phase==ReceptionPhase.NoGroups&&transport.Calls==0);
        data.Targets=[new(ConversationKind.Group,"one@chatroom","One",MonitorPreference.Enabled)];receiver.ConfigurationChanged();now=now.AddSeconds(2);
        await receiver.PollAsync();await receiver.PollAsync();Check(receiver.IsRunning&&transport.Calls==1&&state?.Status.Phase==ReceptionPhase.Receiving);
        var firstPlan=transport.Plan!;var grant=firstPlan.Current.Groups.Single();var frame=new IdentityPreviewFrame(firstPlan.Current.Session,1,grant.RoomId,grant.Epoch,123,(uint)now.ToUnixTimeSeconds(),0x7bff,"SYNTHETIC TEXT");
        await transport.Deliver!(frame);await transport.Deliver(frame with{Sequence=2});
        Check(receiver.Saved==1&&receiver.Duplicates==1&&changed==1&&data.Commits==2);
        Check(receiver.AcceptFrame(firstPlan,frame with{RoomId="closed@chatroom"}).Decision==NativeSubmitDecision.NotAuthorized&&data.Commits==2);
        data.Targets=[data.Targets[0] with{Preference=MonitorPreference.Closed}];receiver.ConfigurationChanged();
        Check(receiver.AcceptFrame(firstPlan,frame with{ServerId=124}).Decision==NativeSubmitDecision.NotAuthorized);
        var pausing=receiver.PauseForRestoreAsync();Check(!pausing.IsCompleted&&!data.Auto);transport.Complete();await pausing;
        Check(!receiver.IsRunning&&state?.Status.Phase==ReceptionPhase.Disabled);
        await receiver.PollAsync();Check(transport.Calls==1);
        data.Auto=true;data.Targets=[data.Targets[0] with{Preference=MonitorPreference.Enabled}];now=now.AddSeconds(3);await receiver.PollAsync();
        Check(transport.Calls==2&&transport.Plan!.Current.Session!=firstPlan.Current.Session);
        Check(receiver.AcceptFrame(transport.Plan!,frame).Decision==NativeSubmitDecision.NotAuthorized);
        receiver.Shutdown();Check(receiver.IsClosed&&receiver.AcceptFrame(transport.Plan!,frame).Decision==NativeSubmitDecision.NotAuthorized);
        transport.Complete();await transport.Ended.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var brokenTransport=new FixtureTransport{Fail=true};var broken=new GroupReceptionController(data,clients,brokenTransport,true,()=>now);broken.Initialize();
        await broken.PollAsync();await broken.PollAsync();Check(brokenTransport.Calls==1);await broken.RetryAsync();Check(brokenTransport.Calls==2);broken.Shutdown();

        var directory=new GroupDirectoryCoordinator(data,clients){ReadDirectory=null!,ReadNames=null!};int reads=0,names=0;
        data.Targets=[];
        directory.ReadDirectory=(pid,recent,row,status,token)=>{reads++;row(new("one@chatroom","","LoginSessionIds"));return Task.FromResult(new GroupDirectoryReport(true,0,1,1,0,0,false,true,true));};
        directory.ReadNames=(pid,ids,token)=>{names++;Check(ids.SequenceEqual(new[]{"one@chatroom"}));return Task.FromResult(new GroupNamesReport(true,ids.Length,new Dictionary<string,string>{{ids[0],"Synthetic name"}},1,true,true));};
        await directory.ObserveClientAsync(new(42,100));await directory.ObserveClientAsync(new(42,100));
        Check(reads==1&&names==1&&data.Targets.Single().DisplayName=="Synthetic name"&&!data.Targets.Single().IsEnabled&&!directory.State.IsBusy);
        data.Targets=[data.Targets[0] with{Preference=MonitorPreference.Enabled,LocalAlias="Retained"}];var prior=data.Targets[0];
        directory.ReadDirectory=(pid,recent,row,status,token)=>{reads++;return Task.FromResult(new GroupDirectoryReport(true,0,0,0,0,0,false,true,true));};
        directory.ReadNames=(pid,ids,token)=>{names++;throw new InvalidOperationException("Synthetic failure");};
        await directory.ObserveClientAsync(new(43,200));Check(data.Targets.Single()==prior&&directory.State.Status.Contains("未查询历史群名单")&&names==1);
        directory.ReadDirectory=(pid,recent,row,status,token)=>{reads++;row(new("one@chatroom","","LoginSessionIds"));return Task.FromResult(new GroupDirectoryReport(true,0,1,1,0,0,false,true,true));};
        directory.ReadNames=(pid,ids,token)=>{names++;return Task.FromResult(new GroupNamesReport(true,1,new Dictionary<string,string>{{"outside@chatroom","Forbidden"}},1,true,true));};
        await directory.ObserveClientAsync(new(44,300));Check(data.Targets.Single().DisplayName==prior.DisplayName&&data.Targets.Single().Preference==prior.Preference&&data.Targets.Single().LocalAlias==prior.LocalAlias);
        int priorNames=names;
        directory.ReadDirectory=(pid,recent,row,status,token)=>Task.FromResult(new GroupDirectoryReport(true,0,0,0,0,0,false,false,false));
        await directory.ObserveClientAsync(new(45,400));Check(names==priorNames&&!directory.State.IsBusy);
        directory.ReadDirectory=(pid,recent,row,status,token)=>throw new InvalidOperationException("ExistingGroupReaderFingerprintMismatch_RestartRequired");
        await directory.ObserveClientAsync(new(46,500));Check(names==priorNames&&directory.State.Status.Contains("退出微信"));
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        directory.ReadDirectory=async(pid,recent,row,status,token)=>{entered.TrySetResult();await Task.Delay(Timeout.Infinite,token);throw new Exception("Unreachable");};
        var pending=directory.ObserveClientAsync(new(47,600));await entered.Task;Check(directory.State.IsBusy);directory.Cancel();await pending;
        Check(!directory.State.IsBusy&&data.Targets.Single()==prior);
        directory.Shutdown();await directory.ObserveClientAsync(new(48,700));Check(!directory.State.IsBusy);
        Check(typeof(GroupReceptionController).Assembly.GetReferencedAssemblies().All(x=>x.Name is not "Microsoft.WinUI" and not "Microsoft.UI.Xaml" and not "Microsoft.Data.Sqlite"));
        bool scopeValid=false;var scopedData=new FixtureData{Targets=[new(ConversationKind.Group,"one@chatroom","One",MonitorPreference.Enabled)]};var scopedTransport=new FixtureTransport();
        var denied=new GroupReceptionController(scopedData,clients,scopedTransport,true,()=>now,()=>scopeValid);denied.Initialize();await denied.PollAsync();Check(scopedTransport.Calls==0);denied.Shutdown();
        scopeValid=true;var scoped=new GroupReceptionController(scopedData,clients,scopedTransport,true,()=>now,()=>scopeValid);scoped.Initialize();await scoped.PollAsync();var scopedPlan=scopedTransport.Plan!;var scopedGrant=scopedPlan.Current.Groups.Single();
        scopeValid=false;await scopedTransport.Deliver!(new(scopedPlan.Current.Session,1,scopedGrant.RoomId,scopedGrant.Epoch,900,(uint)now.ToUnixTimeSeconds(),0x7bff,"SYNTHETIC LATE FRAME"));Check(scopedData.Commits==0&&scoped.Saved==0);
        var stopped=scoped.SuspendForAccountSwitchAsync();Check(!stopped.IsCompleted);scopedTransport.Complete();await stopped;Check(!scoped.IsRunning);
        var scopedDirectory=new GroupDirectoryCoordinator(scopedData,clients){GrantIsCurrent=()=>scopeValid,ReadDirectory=(pid,recent,row,status,token)=>throw new Exception("Must not call native transport without account scope"),ReadNames=(pid,ids,token)=>throw new Exception("Must not read names without scope")};
        await scopedDirectory.RefreshAsync();Check(!scopedDirectory.State.IsBusy&&scopedDirectory.State.Status.Contains("尚未确认"));scopedDirectory.Shutdown();
        var interruptedData=new FixtureData();var interrupted=new GroupDirectoryCoordinator(interruptedData,clients){
            ReadDirectory=(pid,recent,row,status,token)=>{row(new("staged@chatroom","Synthetic staged group"));throw new InvalidOperationException("Synthetic failure after a row");},
            ReadNames=(pid,ids,token)=>throw new Exception("No names read after failed directory")
        };
        await interrupted.ObserveClientAsync(new(99,900));Check(interruptedData.Targets.Length==0);interrupted.Shutdown();
        return checks;
    }
    private sealed class FixtureClients : IWeChatProcessLocator
    {
        public WeChatProcess? Current;
        public Task<WeChatProcess?> FindAsync(CancellationToken token=default)=>Task.FromResult(Current);
    }
    private sealed class FixtureTransport : IGroupReceiverTransport
    {
        public int Calls;public bool Fail;public GroupMonitorPlan? Plan;public Func<IdentityPreviewFrame,Task>? Deliver;
        private TaskCompletionSource? completion;
        public TaskCompletionSource Ended=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task RunAsync(int pid,GroupMonitorPlan plan,ConfiguredGroupControl control,Func<IdentityPreviewFrame,Task> receive,Action<GroupMonitorNotice> notice,CancellationToken token)
        {
            Calls++;if(Fail)throw new InvalidOperationException("Synthetic transport failure");Plan=plan;Deliver=receive;completion=new(TaskCreationOptions.RunContinuationsAsynchronously);Ended=new(TaskCreationOptions.RunContinuationsAsynchronously);
            notice(new("GroupMonitorStarted",plan.Current.Revision,plan.Current.Groups.Length));
            try{await completion.Task.WaitAsync(token);}finally{Ended.TrySetResult();}
        }
        public void Complete()=>completion!.TrySetResult();
    }
    private sealed class FixtureData : IGroupReceptionData,IGroupDirectoryData
    {
        public MonitorTarget[] Targets=[];public bool Auto;public int Commits;
        private readonly HashSet<ulong> ids=[];
        public MonitorTarget[] MonitorTargets()=>Targets.ToArray();
        public bool AutoReceiveConfiguredGroups()=>Auto;
        public void SaveAutoReceiveConfiguredGroups(bool enabled)=>Auto=enabled;
        public NativeSubmitResult SubmitNative(NativeMessageInput input,NativeCaptureScope scope){NativeMessageChecks.Validate(input,scope);Commits++;return new(ids.Add(input.ServerId)?NativeSubmitDecision.Added:NativeSubmitDecision.Duplicate);}
        public MonitorTarget ObserveGroup(string room,string name,string source="ClientContactObservation")
        {
            var prior=Targets.SingleOrDefault(x=>x.TargetId==room);var after=prior is null?new(ConversationKind.Group,room,name,Source:source):prior with{DisplayName=string.IsNullOrWhiteSpace(name)?prior.DisplayName:name};Targets=Targets.Where(x=>x.TargetId!=room).Append(after).ToArray();return after;
        }
        public int ApplyGroupDirectory(IReadOnlyList<DirectoryGroup> groups,DateTimeOffset? observedAt){foreach(var group in groups)ObserveGroup(group.RoomId,group.Name,group.Source);return groups.Count;}
        public int MergeKnownGroupNames(IReadOnlyDictionary<string,string> names,DateTimeOffset? observedAt=null){int updates=0;Targets=Targets.Select(x=>{if(!names.TryGetValue(x.TargetId,out var name))return x;updates++;return x with{DisplayName=name};}).ToArray();return updates;}
    }
}
