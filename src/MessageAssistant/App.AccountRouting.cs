using MessageAssistant.Receiving;
using Microsoft.UI.Xaml;
using System.Text.Json;

namespace MessageAssistant;

public partial class App
{
    private readonly DispatcherTimer accountTimer=new(){Interval=TimeSpan.FromSeconds(2)};
    private AccountSessionCoordinator? accountRouting;
    private WeChatClientSelection? clientSelection;
    private string? clientChoicePath;
    internal MainWindow? CurrentAccountWindow=>_window;
    internal AccountWindowRouter CreateAccountRouter(string root,bool enableNative=true)=>new(root,()=>_window,window=>{_window=window;AttachWindowLifetime(window);ConfigureAccountChoiceWindow(window);},enableNative,clientSelection);
    private void ConfigureAccountChoiceWindow(MainWindow window)
    {
        if(clientSelection is null)return;
        window.ConfigureAccountChoices(PollSelectedClientAsync,async process=>{
            clientSelection.Select(process); // Synchronously invalidates old generation guards.
            window.RenderAccountChoices(clientSelection);
            window.ShowAccountIdentityStatus("所选微信已变化，正在停止原接收并确认登录账号。");
            try{if(clientChoicePath!=null)File.WriteAllText(clientChoicePath,JsonSerializer.Serialize(process));}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){window.ShowAccountIdentityStatus("本次选择已应用，记住选择失败；下次打开需要重新选择。");}
            await PollSelectedClientAsync();
        });
        window.RenderAccountChoices(clientSelection);
    }
    private async Task PollSelectedClientAsync()
    {
        if(accountRouting is null||clientSelection is null)return;
        await accountRouting.PollAsync();
        _window?.RenderAccountChoices(clientSelection);
    }
    private void AttachWindowLifetime(MainWindow window)
    {
        window.Closed+=(_,_)=>{
            if(!ReferenceEquals(_window,window))return;
            accountTimer.Stop();accountRouting?.Shutdown();DesktopAlerts?.Dispose();_workspaceLease?.Dispose();_workspaceLease=null;
        };
    }
    private void StartAccountRouting(string root)
    {
        clientSelection=new(new WeChatClientCatalog());
        clientChoicePath=Path.Combine(root,"selected-wechat.json");
        try{if(File.Exists(clientChoicePath)){clientSelection.RequireChoice();if(new FileInfo(clientChoicePath).Length<1024&&JsonSerializer.Deserialize<WeChatProcess>(File.ReadAllText(clientChoicePath)) is{} hint)clientSelection.RestoreHint(hint);}}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){clientSelection.RequireChoice();}
        var host=CreateAccountRouter(root);
        ConfigureAccountChoiceWindow(_window!);
        accountRouting=new(clientSelection,new NativeWeChatAccountProvider(),host);
        host.ShowIdentityStatus(AccountIdentityProfile.RuntimeValidated?"正在确认当前登录账号；旧记录暂按未绑定数据显示。":"账号识别待本机切换验收，自动接收未启动；旧记录保留且未自动分配。");
        if(!AccountIdentityProfile.RuntimeValidated)return;
        accountTimer.Tick+=async(_,_)=>await PollSelectedClientAsync();accountTimer.Start();
        _window?.DispatcherQueue.TryEnqueue(async()=>{await PollSelectedClientAsync();if(clientSelection.Selected is null&&clientSelection.Clients.Count>1)_window?.ShowAccountChoices();});
    }
}
