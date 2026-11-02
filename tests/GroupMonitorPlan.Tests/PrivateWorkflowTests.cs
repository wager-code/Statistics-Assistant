using System.Buffers.Binary;
using MessageAssistant.Core;
using MessageAssistant.Receiving;
using MessageAssistant.Storage;
static class PrivateWorkflowTests
{
    public static async Task<int> Run()
    {
        int count=0;void Check(bool ok){if(!ok)throw new Exception("Private workflow "+(count+1));count++;}
        var now=DateTimeOffset.UtcNow;var target=new MonitorTarget(ConversationKind.Direct,"wxid_synthetic_peer","Synthetic private",MonitorPreference.Enabled);var group=new MonitorTarget(ConversationKind.Group,"private_fixture@chatroom","Synthetic group",MonitorPreference.Enabled);
        var defaultPlan=new GroupMonitorPlan(now);Check(defaultPlan.Reconcile([target,group],true,now).Groups.Length==1&&!ConversationReceptionProfile.PrivateRuntimeValidated);
        var plan=new GroupMonitorPlan(now,true);var selection=plan.Reconcile([target,group],true,now);Check(selection.Groups.Length==2&&selection.Groups.Single(x=>x.RoomId==target.TargetId).Kind==ConversationKind.Direct);
        var encoded=selection.EncodeNative();int index=Array.FindIndex(selection.Groups,x=>x.RoomId==target.TargetId);Check(BinaryPrimitives.ReadUInt32LittleEndian(encoded.AsSpan(4))==2&&BinaryPrimitives.ReadUInt32LittleEndian(encoded.AsSpan(32+index*272+260))==1);
        bool productionRefused=false;try{await ConfiguredGroupMonitorRunner.RunAsync("unused",0,plan,new(),_=>Task.CompletedTask,_=>{},CancellationToken.None);}catch(InvalidOperationException ex){productionRefused=ex.Message.Contains("私聊");}Check(productionRefused);
        string root=Path.Combine(Path.GetTempPath(),"PrivateWorkflowFixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            var owner=AccountKey.FromStableIdentity("wxid_synthetic_owner");var store=new MessageStore(Path.Combine(root,"account.db"),owner);var direct=store.SaveMonitor(target,null);store.SaveMonitor(group,null);store.SaveAutoReceiveConfiguredGroups(true);
            var service=new MessageService(store);var grant=selection.Groups.Single(x=>x.RoomId==target.TargetId);var input=new NativeMessageInput(selection.Session,target.TargetId,grant.Epoch,5,(uint)now.ToUnixTimeSeconds(),0x900,"01各10",now){Kind=ConversationKind.Direct};var scope=new NativeCaptureScope(selection.Session,target.TargetId,grant.Epoch,grant.SinceUnix){Kind=ConversationKind.Direct};
            var first=service.SubmitNative(input,scope);Check(first.Decision==NativeSubmitDecision.Added&&first.Message?.Origin==MessageOrigin.WeChatPrivate&&first.Message.NativeIdentity?.Kind==ConversationKind.Direct);
            Check(service.SubmitNative(input,scope).Decision==NativeSubmitDecision.Duplicate&&store.Stats().Total==1);
            Check(service.SubmitNative(input with{ServerId=6},scope).Decision==NativeSubmitDecision.Added&&store.Stats().Total==2);
            bool wrongKind=false;try{service.SubmitNative(input,scope with{Kind=ConversationKind.Group});}catch(InvalidDataException){wrongKind=true;}Check(wrongKind);
            Check(service.SubmitNative(input with{RoomId="wxid_unselected"},scope with{RoomId="wxid_unselected"}).Decision==NativeSubmitDecision.NotAuthorized);
            var closed=store.SaveMonitor(direct with{Preference=MonitorPreference.Closed},direct.Revision);Check(service.SubmitNative(input with{ServerId=7},scope).Decision==NativeSubmitDecision.NotAuthorized);
            Check(store.MonitorTargets().Single(x=>x.Kind==ConversationKind.Group).IsEnabled);
            store.SaveMonitor(closed with{Preference=MonitorPreference.Enabled},closed.Revision);var prefixed=service.SubmitNative(input with{ServerId=8,RawText="wxid_synthetic_sender:\n01各10"},scope).Message!;Check(prefixed.RecognitionText==prefixed.RawText&&!prefixed.IsRecognized&&prefixed.SourceEvidence.SenderCandidate==null&&prefixed.SourceEvidence.Display.Contains("私聊用户ID"));
            Check(NativeMessageChecks.Fingerprint("a",1)!=NativeMessageChecks.Fingerprint("a",1,ConversationKind.Direct));
            store.DeleteRecords([new(first.Message!.Id,first.Message.Revision)]);Check(service.SubmitNative(input,scope).Decision==NativeSubmitDecision.DeletedReplay);
            var unbound=new MessageStore(Path.Combine(root,"legacy.db"));unbound.SaveMonitor(target,null);Check(new MessageService(unbound).SubmitNative(input,scope).Decision==NativeSubmitDecision.NotAuthorized);
            var reopened=new MessageStore(store.DatabasePath,owner);Check(reopened.Stats().Total==2&&reopened.Query().All(x=>x.Origin==MessageOrigin.WeChatPrivate));
            Check(reopened.Query(group:target.TargetId).Count==2);
            var peerFilter=new OverviewFilter(null,"Peer",target.TargetId);var peerView=reopened.GetOverviewWorkspace(peerFilter);Check(peerView.Statistics.Stats.Total==2&&peerView.Statistics.Stats.Groups==1&&peerView.Numbers.NumberAmount==10);Check(reopened.GetAuditSnapshot(peerFilter).Records.Count==2);
            var groupScope=new NativeCaptureScope(selection.Session,group.TargetId,1,grant.SinceUnix);var groupInput=input with{Kind=ConversationKind.Group,RoomId=group.TargetId,ServerId=201};var old=service.SubmitNative(groupInput,groupScope).Message!;
            store.ObserveGroup(group.TargetId,"Renamed synthetic group");service.SubmitNative(groupInput with{ServerId=202,SentUnix=groupInput.SentUnix+1,ObservedAt=now.AddSeconds(1)},groupScope);service.Review(old.Id,ReviewStatus.Confirmed,null,null,null,null,false,expectedRevision:old.Revision);
            var groupFilter=new OverviewFilter(null,"Group ID",group.TargetId);var groupView=store.GetOverviewWorkspace(groupFilter);Check(groupView.Statistics.Stats.Total==2&&groupView.Statistics.Stats.Groups==1&&groupView.Numbers.NumberAmount==20);Check(store.GetOverview(groupFilter).Stats.Total==2&&store.GetOverview(groupFilter).Stats.Groups==1);var audit=store.GetAuditSnapshot(groupFilter);Check(audit.Records.Count==2&&audit.History[old.Id].Count==1);Check(store.Stats(group:group.TargetId).Total==2);
            var sameName=store.SaveMonitor(new(ConversationKind.Group,"same_name_fixture@chatroom","Renamed synthetic group",MonitorPreference.Enabled),null);service.SubmitNative(groupInput with{ServerId=203,RoomId=sameName.TargetId},groupScope with{RoomId=sameName.TargetId});Check(store.GetOverviewWorkspace(new(null,"All")).Statistics.GroupCounts.Count(x=>x.GroupId!=null&&x.Label.Contains("Renamed synthetic group"))==2);
        }finally{string resolved=Path.GetFullPath(root),prefix=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;if(!resolved.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(resolved).StartsWith("PrivateWorkflowFixture-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe cleanup");Directory.Delete(resolved,true);}
        return count;
    }
}
