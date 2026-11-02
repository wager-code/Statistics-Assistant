using MessageAssistant.Core;
using MessageAssistant.Receiving;
using MessageAssistant.Storage;
static class AlertWorkflowTests
{
    public static async Task<int> Run()
    {
        int checks=0;void Check(bool ok){if(!ok)throw new Exception("Alert workflow check "+(checks+1));checks++;}
        var at=DateTimeOffset.Now;long unix=at.ToUnixTimeSeconds();
        var rule=new KeywordRule("alert-fixture","Synthetic keyword","Meeting",["meeting"],"alert_fixture@chatroom"){AlertEnabled=true};
        var decision=Recognition.Unknown("Synthetic");
        var message=new MessageRecord("fixture","fixture","Synthetic group","meeting",MessageOrigin.WeChatGroup,at,decision,decision){NativeIdentity=new("alert_fixture@chatroom","1",at,at,Guid.NewGuid(),1)};
        Check(AlertPolicy.Create(message,[rule],new(),at)?.Delivery==AlertDelivery.Pending);
        Check(AlertPolicy.Create(message with{Origin=MessageOrigin.ManualInput},[rule],new(),at)==null);
        Check(AlertPolicy.Create(message,[rule with{AlertEnabled=false}],new(),at)==null);
        Check(AlertPolicy.Create(message,[rule with{Enabled=false}],new(),at)==null);
        Check(AlertPolicy.Create(message,[rule with{GroupScope="another@chatroom"}],new(),at)==null);
        Check(AlertPolicy.Create(message,[rule],new(false),at)?.Delivery==AlertDelivery.Disabled);
        var quiet=new AlertSettings(true,true,1320,480);
        Check(quiet.IsQuiet(new(2026,1,1,22,0,0,TimeSpan.Zero))&&quiet.IsQuiet(new(2026,1,2,7,59,0,TimeSpan.Zero))&&!quiet.IsQuiet(new(2026,1,2,8,0,0,TimeSpan.Zero)));
        Check(new AlertSettings(true,true,600,660).IsQuiet(new(2026,1,1,10,0,0,TimeSpan.Zero))&&!new AlertSettings(true,true,600,660).IsQuiet(new(2026,1,1,11,0,0,TimeSpan.Zero)));
        bool invalid=false;try{new AlertSettings(true,true,1,1).Validate();}catch(ArgumentException){invalid=true;}Check(invalid);
        Check(AlertPolicy.Create(message,[rule,rule with{Id="second"}],new(),at)?.RuleNames.Length==1);
        string root=Path.Combine(Path.GetTempPath(),"AlertWorkflowFixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            var store=new MessageStore(Path.Combine(root,"messages.db"));store.SaveRule(rule);var group=store.ObserveGroup("alert_fixture@chatroom","Synthetic group");store.SaveMonitor(group with{Preference=MonitorPreference.Enabled},group.Revision);store.SaveAutoReceiveConfiguredGroups(true);
            var service=new MessageService(store);Guid session=Guid.NewGuid();var input=new NativeMessageInput(session,group.TargetId,1,1,(uint)unix,0x900,"meeting",at);var scope=new NativeCaptureScope(session,group.TargetId,1,unix-10);
            var sink=new Sink();var controller=new AlertController(store,sink,()=>true,()=>at.AddSeconds(-1));controller.Initialize();
            Check(service.SubmitNative(input,scope).Decision==NativeSubmitDecision.Added&&store.Alerts().Count==1);
            Check(service.SubmitNative(input,scope).Decision==NativeSubmitDecision.Duplicate&&store.Alerts().Count==1);
            await controller.PollAsync();await controller.PollAsync();Check(sink.Calls==1&&store.Alerts().Single().Delivery==AlertDelivery.Submitted);
            service.Submit("meeting","Synthetic group",MessageOrigin.ManualInput);Check(store.Alerts().Count==1);
            service.SubmitNative(input with{ServerId=2},scope);store.SaveAlertSettings(new(false));await controller.PollAsync();Check(sink.Calls==1&&store.Alerts().Count(x=>x.Delivery==AlertDelivery.Disabled)==1);
            store.SaveAlertSettings(new());service.SubmitNative(input with{ServerId=3},scope);var claim=store.ClaimAlert(at.AddSeconds(-10),at);Check(claim?.Delivery==AlertDelivery.Sending);store.SuppressPendingAlerts(AlertDelivery.Expired);Check(store.Alerts().Single(x=>x.MessageId==claim!.MessageId).Delivery==AlertDelivery.Uncertain);
            service.SubmitNative(input with{ServerId=4},scope);controller.Shutdown();var reopened=new AlertController(store,sink,()=>true);reopened.Initialize();await reopened.PollAsync();Check(sink.Calls==1&&store.Alerts().Any(x=>x.Delivery==AlertDelivery.Expired));reopened.Shutdown();
            var failing=new Sink{Fail=true};var failedController=new AlertController(store,failing,()=>true,()=>at.AddSeconds(-1));failedController.Initialize();service.SubmitNative(input with{ServerId=5},scope);await failedController.PollAsync();Check(failing.Calls==1&&store.Alerts().Any(x=>x.Delivery==AlertDelivery.Failed&&x.ErrorCode!.StartsWith("0x")));await failedController.PollAsync();Check(failing.Calls==1);failedController.Shutdown();
            bool grant=true;var locked=new AlertController(store,sink,()=>grant,()=>at.AddSeconds(-1));locked.Initialize();service.SubmitNative(input with{ServerId=6},scope);grant=false;await locked.PollAsync();Check(sink.Calls==1);locked.Shutdown();
            string backup=Path.Combine(root,"backup.db");store.Backup(backup);store.SaveAutoReceiveConfiguredGroups(false);store.RestoreBackup(backup,false);Check(store.Alerts().All(x=>x.Delivery is not (AlertDelivery.Pending or AlertDelivery.Sending)));
            store.ClearAlertHistory();Check(store.Alerts().Count==0&&store.Stats().Total==7);
            store.SaveAutoReceiveConfiguredGroups(true);Check(service.SubmitNative(input with{ServerId=7},scope).Decision==NativeSubmitDecision.Added&&store.Alerts().Count==1);store.ClearMessages();Check(store.Alerts().Count==0);
            var waitingStore=new MessageStore(Path.Combine(root,"waiting.db"));waitingStore.SaveRule(rule);var waitingTarget=waitingStore.ObserveGroup(group.TargetId,"Synthetic wait");waitingStore.SaveMonitor(waitingTarget with{Preference=MonitorPreference.Enabled},waitingTarget.Revision);waitingStore.SaveAutoReceiveConfiguredGroups(true);
            var blocking=new BlockingSink();var waitingController=new AlertController(waitingStore,blocking,()=>true,()=>at.AddSeconds(-1));waitingController.Initialize();new MessageService(waitingStore).SubmitNative(input with{ServerId=101},scope);
            var sending=waitingController.PollAsync();await blocking.Entered.Task;waitingController.Shutdown();var drained=waitingController.WaitStoppedAsync();Check(!drained.IsCompleted);blocking.Continue.TrySetResult();await sending;await drained;Check(waitingStore.Alerts().Single().Delivery==AlertDelivery.Submitted);await waitingController.PollAsync();Check(blocking.Calls==1);
        }finally{string resolved=Path.GetFullPath(root),prefix=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;if(!resolved.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(resolved).StartsWith("AlertWorkflowFixture-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe cleanup");Directory.Delete(resolved,true);}
        return checks;
    }
    private sealed class Sink:IDesktopAlertSink{public int Calls;public bool Fail;public Task ShowAsync(CancellationToken token){Calls++;if(Fail)throw new InvalidOperationException("Synthetic failure");return Task.CompletedTask;}}
    private sealed class BlockingSink:IDesktopAlertSink{public int Calls;public TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously),Continue=new(TaskCreationOptions.RunContinuationsAsynchronously);public async Task ShowAsync(CancellationToken token){Calls++;Entered.TrySetResult();await Continue.Task.WaitAsync(token);}}
}
