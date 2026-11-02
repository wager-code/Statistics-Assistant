using MessageAssistant.Core;
namespace MessageAssistant.Receiving;

// Delivery is deliberately at-most-once. A crash after OS submission cannot be
// distinguished from a crash before it, so Sending records are never replayed.
public sealed class AlertController(IAlertData data,IDesktopAlertSink sink,Func<bool> grant,Func<DateTimeOffset>? clock=null)
{
    private readonly Func<DateTimeOffset> now=clock??(()=>DateTimeOffset.UtcNow);
    private DateTimeOffset started;
    private bool initialized,busy,closed;
    private TaskCompletionSource? stopped;
    public event Action? Changed;
    public void Initialize(){if(initialized)return;initialized=true;started=now();data.SuppressPendingAlerts(AlertDelivery.Expired);}
    public async Task PollAsync(CancellationToken token=default)
    {
        if(closed||busy||!initialized||!grant())return;busy=true;stopped=new(TaskCreationOptions.RunContinuationsAsynchronously);
        try{
            token.ThrowIfCancellationRequested();var row=data.ClaimAlert(started,now());if(row is null)return;
            if(row.Delivery!=AlertDelivery.Sending){Changed?.Invoke();return;}
            if(closed||!grant()){data.FinishAlert(row.Id,AlertDelivery.Expired);Changed?.Invoke();return;}
            try{await sink.ShowAsync(token);data.FinishAlert(row.Id,AlertDelivery.Submitted);}
            catch(OperationCanceledException){data.FinishAlert(row.Id,AlertDelivery.Uncertain);}
            catch(Exception ex){data.FinishAlert(row.Id,AlertDelivery.Failed,"0x"+ex.HResult.ToString("X8"));}
            Changed?.Invoke();
        }finally{busy=false;stopped.TrySetResult();}
    }
    public void Shutdown(){closed=true;}
    public Task WaitStoppedAsync()=>busy?stopped!.Task:Task.CompletedTask;
}
