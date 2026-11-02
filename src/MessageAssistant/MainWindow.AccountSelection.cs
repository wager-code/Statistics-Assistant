using System.Diagnostics;
using System.Runtime.InteropServices;
using MessageAssistant.Receiving;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    private sealed record ClientChoiceRow(WeChatProcess Process,string Title,string Metadata,string Status,string ConnectLabel,bool CanConnect);
    private Func<Task>? refreshAccountChoices;
    private Func<WeChatProcess,Task>? chooseAccountClient;
    private string? accountChoiceSignature;
    internal void ConfigureAccountChoices(Func<Task> refresh,Func<WeChatProcess,Task> choose){refreshAccountChoices=refresh;chooseAccountClient=choose;}
    internal void RenderAccountChoices(WeChatClientSelection selection)
    {
        var chosen=selection.Selected;
        bool bound=chosen!=null&&selection.IsSelected(chosen)&&_store?.BoundAccount is not null&&_accountGrant();
        WeChatSelectionSummary.Text=chosen is null?$"检测到 {selection.Clients.Count} 个微信 · 请选择连接对象":!selection.IsSelected(chosen)?$"所选微信（进程 {chosen.Pid}）已退出或无法访问，请重新选择":$"当前选择：微信 · 进程 {chosen.Pid}"+(bound?" · 账号已确认":" · 正在确认登录身份");
        var rows=selection.Clients.Select(x=>{
            bool supported=x.Version=="4.1.10.27",selected=x.Process==chosen;
            string status=!supported?"当前接入仅支持已验证版本 4.1.10.27":selected?(bound?"已连接 · 使用该账号独立数据":"已选择 · 登录身份确认中"):"未连接 · 登录状态将在选中后验证";
            return new ClientChoiceRow(x.Process,$"微信 · 进程 {x.Process.Pid}",$"版本 {x.Version}  ·  启动 {new DateTime(x.Process.Started,DateTimeKind.Utc).ToLocalTime():MM-dd HH:mm:ss}",status,selected&&bound?"已连接":"连接此微信",supported&&!(selected&&bound));
        }).ToArray();
        string signature=string.Join(";",rows.Select(x=>$"{x.Process.Pid}/{x.Process.Started}/{x.Status}/{x.CanConnect}"));
        if(signature!=accountChoiceSignature){accountChoiceSignature=signature;WeChatAccountsList.ItemsSource=rows;}
        WeChatAccountsEmpty.Visibility=rows.Length==0?Visibility.Visible:Visibility.Collapsed;
    }
    internal void ShowAccountChoices()=>SelectPage("accounts");
    private async void RefreshWeChatAccountsClick(object sender,RoutedEventArgs e){try{if(refreshAccountChoices!=null)await refreshAccountChoices();else WeChatAccountStatus.Text="此合成测试窗口未连接真实微信。";}catch(Exception ex){WeChatAccountStatus.Text=MonitoringError.Describe(ex);}}
    private async void ConnectWeChatClick(object sender,RoutedEventArgs e){try{if(sender is FrameworkElement{Tag:WeChatProcess process}&&chooseAccountClient!=null)await chooseAccountClient(process);}catch(Exception ex){WeChatAccountStatus.Text=MonitoringError.Describe(ex);}}
    private void LocateWeChatClick(object sender,RoutedEventArgs e)
    {
        try{
            if(sender is not FrameworkElement{Tag:WeChatProcess identity})return;
            using var process=Process.GetProcessById(identity.Pid);
            if(process.ProcessName!="Weixin"||process.StartTime.ToUniversalTime().Ticks!=identity.Started)throw new InvalidOperationException("这个微信已退出，请刷新列表。");
            var handle=process.MainWindowHandle;
            if(handle==IntPtr.Zero)throw new InvalidOperationException("微信主窗口暂不可见，请从任务栏打开后再试。");
            ShowWindowAsync(handle,9);
            if(!SetForegroundWindow(handle))WeChatAccountStatus.Text="Windows未允许自动切到前台，请点击任务栏中对应的微信。";
        }catch(Exception ex){WeChatAccountStatus.Text=MonitoringError.Describe(ex);}
    }
    [DllImport("user32.dll")]private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]private static extern bool ShowWindowAsync(IntPtr window,int command);
}
