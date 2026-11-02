using MessageAssistant.Receiving;
using Microsoft.UI.Xaml;
namespace MessageAssistant;
public sealed partial class MainWindow
{
    private readonly DispatcherTimer alertTimer=new(){Interval=TimeSpan.FromSeconds(1)};
    private AlertController? alerts;
    private void InitializeAlerts()
    {
        if(_store is null)return;AlertPage.Configure(_store);AlertPage.OpenRecord+=NavigateTo;
        var sink=((App)Application.Current).DesktopAlerts;
        if(sink!=null){_ = AlertPage.SetStartupAsync(new WindowsStartupControl());AlertPage.SendTest=()=>sink.ShowAsync(CancellationToken.None);ResumeAlerts();alertTimer.Tick+=async(_,_)=>{try{if(alerts!=null)await alerts.PollAsync();}catch(Exception ex){StopAlerts();Show("提醒处理已停止（0x"+ex.HResult.ToString("X8")+"），消息记录仍保留。",true);}};}
        Closed+=(_,_)=>StopAlerts();
    }
    private void StopAlerts(){alertTimer.Stop();alerts?.Shutdown();}
    private async Task StopAlertsAsync(){StopAlerts();if(alerts!=null)await alerts.WaitStoppedAsync().WaitAsync(TimeSpan.FromSeconds(10));}
    private void ResumeAlerts(){var sink=((App)Application.Current).DesktopAlerts;if(_store is null||sink is null)return;alerts=new(_store,sink,_accountGrant);alerts.Initialize();alerts.Changed+=()=>{if(_page=="alerts")AlertPage.Refresh();};alertTimer.Start();}
    public void OpenAlerts(){Activate();SelectPage("alerts");}
}
