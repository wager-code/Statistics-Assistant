using System.Diagnostics;
using System.Runtime.InteropServices;
using MessageAssistant.Receiving;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    private sealed record ClientChoiceRow(WeChatProcess Process,string Title,string Metadata,string Status,string ConnectLabel,bool CanConnect,bool Selected,bool Connected,string StateLabel)
    {
        public Brush CardBackground=>new SolidColorBrush(Selected?Microsoft.UI.ColorHelper.FromArgb(255,241,250,246):Microsoft.UI.Colors.White);
        public Brush CardBorder=>new SolidColorBrush(Selected?Microsoft.UI.ColorHelper.FromArgb(255,0,134,93):Microsoft.UI.ColorHelper.FromArgb(255,214,223,221));
        public Brush IconBackground=>new SolidColorBrush(Selected?Microsoft.UI.ColorHelper.FromArgb(255,223,244,234):Microsoft.UI.ColorHelper.FromArgb(255,239,243,245));
        public Visibility ActionVisibility=>Connected?Visibility.Collapsed:Visibility.Visible;
        public Visibility ConnectedVisibility=>Connected?Visibility.Visible:Visibility.Collapsed;
    }
    private Func<Task>? refreshAccountChoices;
    private Func<WeChatProcess,Task>? chooseAccountClient;
    private string? accountChoiceSignature;
    internal void ConfigureAccountChoices(Func<Task> refresh,Func<WeChatProcess,Task> choose){refreshAccountChoices=refresh;chooseAccountClient=choose;}
    internal void RenderAccountChoices(WeChatClientSelection selection)
    {
        var chosen=selection.Selected;
        bool bound=chosen!=null&&selection.IsSelected(chosen)&&selection.Clients.Any(x=>x.Process==chosen&&x.Version=="4.1.10.27")&&_store?.BoundAccount is not null&&_accountGrant();
        int currentIndex=selection.Clients.ToList().FindIndex(x=>x.Process==chosen)+1;
        WeChatSelectionSummary.Text=chosen is null?"请选择要连接的微信":!selection.IsSelected(chosen)?"所选微信已退出，请重新选择":(bound?"当前连接：":"当前选择：")+$"微信窗口 {currentIndex}";
        WeChatSelectionDetail.Text=bound?$"已开启 {Store.MonitorTargets().Count(x=>x.Kind==MessageAssistant.Core.ConversationKind.Group&&x.IsEnabled)} 个监控群 · 本机独立保存":chosen is null?"选择后确认登录身份，并加载该账号的监控设置。":"正在确认登录身份，确认后加载独立群配置与本地记录。";
        WeChatClientCount.Text=$"可连接的微信  {selection.Clients.Count}";
        WeChatTechnicalInfo.Text=string.Join("\n",selection.Clients.Select((x,i)=>$"微信窗口 {i+1} · 进程 {x.Process.Pid} · 启动 {new DateTime(x.Process.Started,DateTimeKind.Utc).ToLocalTime():yyyy-MM-dd HH:mm:ss} · 版本 {x.Version}"));
        var rows=selection.Clients.Select((x,index)=>{
            bool supported=x.Version=="4.1.10.27",selected=x.Process==chosen;
            string status=!supported?"当前接入仅支持已验证版本 4.1.10.27":selected?(bound?"使用该账号独立的群配置与本地记录。":"登录身份确认中，确认后加载该账号数据。"):"选择后确认登录状态，并加载该账号数据。";
            return new ClientChoiceRow(x.Process,$"微信窗口 {index+1}",(selected&&bound?"账号已确认 · ":"")+"微信 "+x.Version,status,selected?"重新确认":"选择此微信",supported&&!(selected&&bound),selected,selected&&bound,!supported?"版本不支持":selected?(bound?"当前连接":"已选择") :"未连接");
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
