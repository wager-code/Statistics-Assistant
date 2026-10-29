using MessageAssistant.Core;
using MessageAssistant.Receiving;

namespace MessageAssistant;
public sealed partial class MainWindow
{
    public async Task<object> RunNativeWorkflowSmokeAsync(string directory)
    {
        if(!Root.IsLoaded){var ready=new TaskCompletionSource();Microsoft.UI.Xaml.RoutedEventHandler? loaded=null;loaded=(_,_)=>{Root.Loaded-=loaded;ready.TrySetResult();};Root.Loaded+=loaded;await ready.Task;}
        if(captureEnabled||Store.Stats().Total!=0)throw new InvalidOperationException("合成流程测试必须关闭真实接收并使用空库。");
        var target=Store.SaveMonitor(new(ConversationKind.Group,"native_fixture@chatroom","合成流程群",MonitorPreference.Enabled),null);
        var now=DateTimeOffset.UtcNow;var plan=new GroupMonitorPlan(now.AddSeconds(-5));var selection=plan.Reconcile(Store.MonitorTargets(),true,now);
        var first=new IdentityPreviewFrame(selection.Session,1,target.TargetId,1,123,(uint)now.ToUnixTimeSeconds(),0x7bff,"07.19各20米");
        CommitConfiguredFrame(plan,first);CommitConfiguredFrame(plan,first with{Sequence=2,ServerId=124});CommitConfiguredFrame(plan,first with{Sequence=3});CommitConfiguredFrame(plan,first with{Sequence=4,ServerId=125,RawText="普通合成消息"});
        captureRefresh.Stop();SelectPage("overview");await RefreshOverviewAsync();
        if(Store.Stats().Total!=3||Store.Stats().Recognized!=2||_numberBoardSnapshot?.NumberAmount!=80||duplicateNativeMessages!=1)throw new InvalidOperationException("原生事务到总览的合成流程不一致。");
        plan.Reconcile([target with{Preference=MonitorPreference.Closed}],true,now.AddSeconds(1));
        if(CommitConfiguredFrame(plan,first with{Sequence=5,ServerId=126}).Decision!=NativeSubmitDecision.NotAuthorized||Store.Stats().Total!=3)throw new InvalidOperationException("关闭群后仍然入库。");
        PageSubtitle.Text="合成流程验收：模拟正文与ID → SQLite事务 → 总览；没有连接微信。";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380,1200));await Task.Delay(200);await CaptureRootAsync(directory,"native-workflow-wide.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040,1200));await Task.Delay(200);await CaptureRootAsync(directory,"native-workflow-compact.png");
        // A debounce that restarts on every message starves the overview under continuous traffic.
        // Deliver on the UI dispatcher for longer than the refresh interval, and require a mid-flow update.
        var flowing=new GroupMonitorPlan(DateTimeOffset.UtcNow.AddSeconds(-2));var flow=flowing.Reconcile(Store.MonitorTargets(),true,DateTimeOffset.UtcNow);bool midFlowUpdated=false;
        for(int i=0;i<12;i++){
            CommitConfiguredFrame(flowing,new(flow.Session,(ulong)i+1,target.TargetId,flow.Groups[0].Epoch,200+(ulong)i,(uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),0x7bff,"49/1"));
            await Task.Delay(75);if(i<11&&_numberBoardSnapshot?.NumberAmount>80)midFlowUpdated=true;
        }
        await Task.Delay(400);
        if(!midFlowUpdated||Store.Stats().Total!=15||_numberBoardSnapshot?.NumberAmount!=92)throw new InvalidOperationException("持续消息期间总览未及时刷新。");
        await CaptureRootAsync(directory,"native-continuous-refresh.png");
        return new{Success=true,SyntheticOnly=true,LiveReceiverEnabled=captureEnabled,InitialMessages=3,InitialRecognized=2,InitialUnclassified=1,InitialNumberAmount=80,Messages=15,NumberAmount=92,MidFlowOverviewUpdated=true,SameContentDifferentIds=true,ReplayedIdCountedOnce=true,ClosedGroupRejected=true,RealWeChatDatabaseReceptionVerified=false};
    }
}
