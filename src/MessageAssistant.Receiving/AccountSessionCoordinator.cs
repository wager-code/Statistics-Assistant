using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

public interface IAccountSessionHost
{
    Task SuspendAsync(CancellationToken token);
    Task ActivateAsync(AccountLease account,Func<bool> grantIsCurrent,CancellationToken token);
    void ShowIdentityStatus(string detail);
}

// Serialized on the host synchronization context. Revoke before awaiting old
// receiver cleanup; only activate after cleanup and rechecking the new identity.
public sealed class AccountSessionCoordinator(IWeChatProcessLocator clients,IWeChatAccountProvider accounts,IAccountSessionHost host)
{
    private readonly AccountBinding binding=new();
    private readonly CancellationTokenSource lifetime=new();
    private AccountLease? active;
    private long acceptedSelectionGeneration;
    private bool polling,closed;
    public bool IsCurrent(AccountLease lease)=>!closed&&binding.IsCurrent(lease)&&accounts.IsCurrent(lease)&&(clients is not IWeChatProcessSelection choice||choice.IsSelected(lease.Process)&&choice.Generation==acceptedSelectionGeneration);
    public async Task PollAsync()
    {
        if(polling||closed)return;polling=true;
        try{
            if(active!=null&&!IsCurrent(active))await LoseIdentityAsync("账号身份已变化，正在停止上一账号的接收。");
            long selectionGeneration=(clients as IWeChatProcessSelection)?.Generation??0;
            var process=await clients.FindAsync(lifetime.Token);
            if(process is null){await LoseIdentityAsync(clients is WeChatClientSelection selected&&selected.Clients.Count>1?"检测到多个微信，请在左侧“微信账号”选择要连接的微信。":"所选微信未运行，请在“微信账号”查看或重新选择。旧记录保留。");return;}
            if(clients is IWeChatProcessSelection before&&(!before.IsSelected(process)||before.Generation!=selectionGeneration))return;
            var key=await accounts.IdentifyAsync(process,lifetime.Token);if(closed)return;
            if(clients is IWeChatProcessSelection after&&(!after.IsSelected(process)||after.Generation!=selectionGeneration)){await LoseIdentityAsync("所选微信已变化，正在重新确认账号。");return;}
            if(key is null){await LoseIdentityAsync("当前登录账号尚未确认，自动接收未启动。旧记录保留。");return;}
            acceptedSelectionGeneration=selectionGeneration;
            var next=binding.Observe(process,key)!;
            if(active==next)return;
            // Binding changed synchronously: all old callbacks already fail.
            await host.SuspendAsync(lifetime.Token);active=null;
            if(!IsCurrent(next)){await LoseIdentityAsync("账号确认在切换过程中失效，等待重新核对。");return;}
            await host.ActivateAsync(next,()=>IsCurrent(next),lifetime.Token);
            if(!IsCurrent(next)){await LoseIdentityAsync("账号在切换过程中发生变化，接收已停止。");return;}
            active=next;host.ShowIdentityStatus("当前账号使用独立数据，正在刷新群信息。");
        }catch(OperationCanceledException)when(lifetime.IsCancellationRequested){}
        catch(Exception ex){
            Revoke();try{await host.SuspendAsync(CancellationToken.None);active=null;}catch{}
            host.ShowIdentityStatus("账号切换未完成："+MonitoringError.Describe(ex));
        }finally{polling=false;}
    }
    private async Task LoseIdentityAsync(string detail)
    {
        Revoke();if(active!=null){await host.SuspendAsync(lifetime.Token);active=null;}host.ShowIdentityStatus(detail);
    }
    private void Revoke(){if(binding.Current is{} current)binding.Observe(current.Process,null);}
    public void Shutdown(){closed=true;Revoke();lifetime.Cancel();}
}
