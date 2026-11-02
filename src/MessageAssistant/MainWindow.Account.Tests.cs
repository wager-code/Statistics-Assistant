using MessageAssistant.Core;
using MessageAssistant.Receiving;
using MessageAssistant.Storage;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    public async Task<object> RunAccountWorkflowSmokeAsync(string directory)
    {
        if(captureEnabled||Store.Stats().Total!=0)throw new InvalidOperationException("Account smoke requires isolated empty data and live receiving disabled.");
        var picker=new WeChatClientSelection(new SyntheticClientCatalog());await picker.RefreshAsync();bool pickerClicked=false;
        ConfigureAccountChoices(async()=>{await picker.RefreshAsync();RenderAccountChoices(picker);},process=>{picker.Select(process);pickerClicked=true;RenderAccountChoices(picker);return Task.CompletedTask;});
        RenderAccountChoices(picker);ShowAccountChoices();Root.UpdateLayout();
        if(_page!="accounts"||Navigation.SelectedItem is not Microsoft.UI.Xaml.Controls.ListBoxItem{Tag:"accounts"}||WeChatAccountsPage.Visibility!=Microsoft.UI.Xaml.Visibility.Visible||WeChatAccountsList.Items.Count!=2||picker.Selected!=null)throw new InvalidOperationException("Account picker page or ambiguous selection failed.");
        await CaptureRootAsync(directory,"wechat-client-selection.png");
        var choiceContainer=WeChatAccountsList.ContainerFromIndex(1) as Microsoft.UI.Xaml.DependencyObject??throw new InvalidOperationException("Second client card was not realized");
        var connect=VisualChild<Microsoft.UI.Xaml.Controls.Button>(choiceContainer)??throw new InvalidOperationException("Client selection button missing");
        if(!connect.IsEnabled||connect.Tag is not WeChatProcess target||target!=picker.Clients[1].Process)throw new InvalidOperationException("Client card binding lost exact process identity");
        var choicePeer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(connect);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)choicePeer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();await Task.Delay(100);
        if(!pickerClicked||picker.Selected!=picker.Clients[1].Process||!WeChatSelectionSummary.Text.Contains("微信窗口 2")||!WeChatTechnicalInfo.Text.Contains("202")||WeChatSelectionSummary.Text.Contains("已确认")||WeChatTechnicalExpander.IsExpanded)throw new InvalidOperationException("Connect action did not select the exact process or claimed unverified login.");
        SelectPage("overview");
        Service.Submit("Synthetic legacy record","Legacy",MessageOrigin.Synthetic);
        var legacyHash=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Store.DatabasePath));
        var app=(App)Microsoft.UI.Xaml.Application.Current;var provider=new SyntheticAccountProvider();
        var router=app.CreateAccountRouter(directory,enableNative:false);
        var flow=new AccountSessionCoordinator(new SyntheticAccountClient(),provider,router);
        var a=AccountKey.FromStableIdentity("wxid_ui_synthetic_a");var b=AccountKey.FromStableIdentity("wxid_ui_synthetic_b");
        provider.Key=a;await flow.PollAsync();var first=app.CurrentAccountWindow!;
        if(ReferenceEquals(first,this)||first.captureEnabled||first.Store.Stats().Total!=0||first.Store.MonitorTargets().Length!=0)throw new InvalidOperationException("Legacy data was assigned to an account or native receiver started.");
        if(first.CompactReceptionText.Text!="微信已连接 · 未开启监控")throw new InvalidOperationException("Confirmed account with zero groups still shows pending identity.");
        first.RenderReception(new(new(ReceptionPhase.NoGroups,"未开启监控",0,0,0,null),[],0,true));
        first.ShowAccountIdentityStatus("当前账号使用独立数据，正在刷新群信息。");
        if(first.CompactReceptionText.Text!="微信已连接 · 未开启监控")throw new InvalidOperationException("Identity success overwrote the connected badge.");
        await first.CaptureRootAsync(directory,"connected-no-monitored-groups.png");
        first.RenderReception(new(new(ReceptionPhase.Receiving,"合成接收状态",1,0,0,null),["shared@chatroom"],42,true));
        if(first.CompactReceptionText.Text!="接收中 · 1个群")throw new InvalidOperationException("Receiving badge missing.");
        first.RenderReception(new(new(ReceptionPhase.NoGroups,"最后一个群已关闭",0,0,0,null),[],42,true));
        if(first.CompactReceptionText.Text!="微信已连接 · 未开启监控")throw new InvalidOperationException("Closing last group lost account connection.");
        first.RenderReception(new(new(ReceptionPhase.Faulted,"合成故障",0,0,0,null),[],42,true));
        if(first.CompactReceptionText.Text!="微信已连接 · 接收异常")throw new InvalidOperationException("Reception fault hidden by account connection.");
        bool locked=false;try{using var unexpected=WorkspaceLocation.Acquire(directory);}catch(InvalidOperationException){locked=true;}if(!locked)throw new InvalidOperationException("Replacing a window released the global workspace lease.");
        first.Store.SaveMonitor(new(ConversationKind.Group,"shared@chatroom","Synthetic shared group",MonitorPreference.Enabled),null);
        first.Service.Submit("Synthetic A message","Shared",MessageOrigin.Synthetic);
        provider.Key=b;await flow.PollAsync();var second=app.CurrentAccountWindow!;
        if(first._accountGrant()||second.captureEnabled||second.Store.Stats().Total!=0||second.Store.MonitorTargets().Length!=0)throw new InvalidOperationException("Account data or grant crossed window boundary.");
        second.Service.Submit("Synthetic B message","Shared",MessageOrigin.Synthetic);
        provider.Key=null;await flow.PollAsync();if(second._accountGrant())throw new InvalidOperationException("Logout retained account grant.");
        second.RenderReception(new(new(ReceptionPhase.Receiving,"过期合成状态",1,0,0,null),["shared@chatroom"],42,true));
        if(second.CompactReceptionText.Text.Contains("已连接")||second.CompactReceptionText.Text.StartsWith("接收中"))throw new InvalidOperationException("Expired account inherited connected badge from a stale receiver PID.");
        provider.Key=a;await flow.PollAsync();var returned=app.CurrentAccountWindow!;
        if(ReferenceEquals(returned,first)||returned.Store.DatabasePath!=first.Store.DatabasePath||returned.Store.Stats().Total!=1||!returned.Store.MonitorTargets().Single().IsEnabled||returned.captureEnabled)throw new InvalidOperationException("Returning account did not restore only its own workspace.");
        if(Store.Stats().Total!=1||!legacyHash.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Store.DatabasePath))))throw new InvalidOperationException("Unassigned legacy database was modified.");
        returned.Title="账号隔离 · 合成验收";await Task.Delay(250);await returned.CaptureRootAsync(directory,"account-workspace.png");
        flow.Shutdown();
        return new{Success=true,SyntheticOnly=true,LiveReceivingEnabled=false,ConnectedWithoutMonitoredGroups=true,LastGroupClosedKeepsConnection=true,ReceptionFaultVisible=true,ExpiredAccountCannotShowConnected=true,ClientPickerNavigationAndConnect=true,AmbiguousClientNotAutoSelected=true,WindowsReplaced=3,GlobalWorkspaceLeaseRetained=locked,AccountStoresSeparated=true,OldGrantRejected=true,LogoutGrantRejected=true,ReturningAccountRestored=true,LegacyDatabaseHashUnchanged=true,RealAccountIdentityVerified=false};
    }
    private sealed class SyntheticAccountClient : IWeChatProcessLocator
    {
        public Task<WeChatProcess?> FindAsync(CancellationToken token=default)=>Task.FromResult<WeChatProcess?>(new(42,100));
    }
    private sealed class SyntheticClientCatalog:IWeChatClientCatalog
    {
        public Task<IReadOnlyList<WeChatClientInfo>> ListAsync(CancellationToken token=default)=>Task.FromResult<IReadOnlyList<WeChatClientInfo>>([new(new(101,DateTime.UtcNow.AddHours(-1).Ticks),"4.1.10.27"),new(new(202,DateTime.UtcNow.Ticks),"4.1.10.27")]);
    }
    private sealed class SyntheticAccountProvider : IWeChatAccountProvider
    {
        public AccountKey? Key;
        public Task<AccountKey?> IdentifyAsync(WeChatProcess process,CancellationToken token)=>Task.FromResult(Key);
        public bool IsCurrent(AccountLease lease)=>Key!=null&&Key==lease.Account;
    }
}
