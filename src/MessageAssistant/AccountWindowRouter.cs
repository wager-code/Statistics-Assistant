using MessageAssistant.Receiving;
using MessageAssistant.Storage;

namespace MessageAssistant;

// WinUI adapter only. The coordinator owns order and identity; this adapter
// chooses the corresponding database and replaces the bound window as a unit.
internal sealed class AccountWindowRouter(string root,Func<MainWindow?> current,Action<MainWindow> replace,bool enableNative=true,IWeChatProcessLocator? clients=null) : IAccountSessionHost
{
    private readonly AccountWorkspaceCatalog catalog=new(root);
    public Task SuspendAsync(CancellationToken token){token.ThrowIfCancellationRequested();return current()?.SuspendAccountReceptionAsync()??Task.CompletedTask;}
    public Task ActivateAsync(AccountLease account,Func<bool> grantIsCurrent,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();if(!grantIsCurrent())throw new InvalidOperationException("账号身份在打开数据前已失效。");
        var previous=current();
        var next=new MainWindow(root,enableLiveReceiver:enableNative,accountDatabasePath:catalog.DatabasePath(account.Account),accountGuard:grantIsCurrent,accountKey:account.Account,clientLocator:clients);
        replace(next);next.Activate();previous?.Close();return Task.CompletedTask;
    }
    public void ShowIdentityStatus(string detail)=>current()?.ShowAccountIdentityStatus(detail);
}
