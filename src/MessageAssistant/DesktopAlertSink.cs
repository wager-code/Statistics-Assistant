using MessageAssistant.Core;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
namespace MessageAssistant;

internal sealed class DesktopAlertSink : IDesktopAlertSink,IDisposable
{
    private bool registered;
    public event Action? Invoked;
    public void Register(){if(registered)return;AppNotificationManager.Default.NotificationInvoked+=OnInvoked;try{AppNotificationManager.Default.Register();registered=true;}catch{AppNotificationManager.Default.NotificationInvoked-=OnInvoked;throw;}}
    private void OnInvoked(AppNotificationManager sender,AppNotificationActivatedEventArgs args)=>Invoked?.Invoke();
    public Task ShowAsync(CancellationToken token){token.ThrowIfCancellationRequested();Register();var notification=new AppNotificationBuilder().AddText("消息助手 · 关键词提醒").AddText("有新消息命中提醒规则，请打开助手核对。").BuildNotification();AppNotificationManager.Default.Show(notification);if(notification.Id==0)throw new InvalidOperationException("Windows未接受提醒，请检查通知权限。");return Task.CompletedTask;}
    public void Dispose(){if(!registered)return;AppNotificationManager.Default.NotificationInvoked-=OnInvoked;AppNotificationManager.Default.Unregister();registered=false;}
}
