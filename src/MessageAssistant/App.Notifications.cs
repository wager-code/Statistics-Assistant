using Microsoft.Windows.AppLifecycle;
using Microsoft.UI.Dispatching;
namespace MessageAssistant;
public partial class App
{
    internal DesktopAlertSink? DesktopAlerts {get;private set;}
    private async Task<bool> InitializeDesktopAlertsAsync(string data)
    {
        var queue=DispatcherQueue.GetForCurrentThread();string key="MessageAssistant-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(data).ToUpperInvariant())));
        var instance=AppInstance.FindOrRegisterForKey(key);
        if(!instance.IsCurrent){await instance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());Exit();return false;}
        instance.Activated+=(_,_)=>queue.TryEnqueue(()=>_window?.OpenAlerts());
        var sink=new DesktopAlertSink();sink.Invoked+=()=>queue.TryEnqueue(()=>_window?.OpenAlerts());
        try{sink.Register();}catch{sink.Dispose();}DesktopAlerts=sink;
        return true;
    }
}
