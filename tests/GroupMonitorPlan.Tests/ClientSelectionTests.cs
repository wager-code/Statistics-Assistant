using MessageAssistant.Core;
using MessageAssistant.Receiving;

internal static class ClientSelectionTests
{
    public static async Task<int> RunAsync()
    {
        int checks=0;void Check(bool value,string why=""){if(!value)throw new InvalidOperationException("Client selection fixture failed at "+checks+": "+why);checks++;}
        var a=new WeChatProcess(101,1000);var b=new WeChatProcess(202,2000);
        var catalog=new Catalog{Rows=[new(a,"4.1.10.27"),new(b,"4.1.10.27")]};
        var selected=new WeChatClientSelection(catalog);
        Check(await selected.FindAsync() is null&&selected.Clients.Count==2);
        selected.Select(a);Check(await selected.FindAsync()==a);
        long generation=selected.Generation;selected.Select(a);Check(selected.Generation==generation);
        selected.Select(b);Check(!selected.IsSelected(a)&&selected.IsSelected(b)&&selected.Generation>generation);
        catalog.Rows=[new(a,"4.1.10.27")];Check(await selected.FindAsync() is null&&selected.Selected==b,"no fallback");
        catalog.Rows=[new(new(b.Pid,b.Started+1),"4.1.10.27")];Check(await selected.FindAsync() is null);
        bool rejected=false;try{selected.Select(b);}catch(InvalidOperationException){rejected=true;}Check(rejected);
        var restored=new WeChatClientSelection(catalog);restored.RestoreHint(b);Check(await restored.FindAsync() is null);
        catalog.Rows=[new(b,"4.1.10.27")];Check(await restored.FindAsync()==b);
        var automatic=new WeChatClientSelection(catalog);Check(await automatic.FindAsync()==b);
        var invalidHint=new WeChatClientSelection(catalog);invalidHint.RequireChoice();Check(await invalidHint.FindAsync() is null,"unreadable prior selection never falls back");
        catalog.Rows=[new(a,"4.1.10.27"),new(b,"4.1.10.27")];Check(await automatic.FindAsync() is null);
        var key=AccountKey.FromStableIdentity("wxid_selection_fixture");var provider=new Accounts{Key=key};var host=new Host();
        selected=new(catalog);
        // Refresh is asynchronous; explicit selection always validates a snapshot.
        await selected.RefreshAsync();selected.Select(a);
        var routing=new AccountSessionCoordinator(selected,provider,host);
        await routing.PollAsync();Check(host.Activations==1&&host.Grant!());var old=host.Grant!;
        selected.Select(b);Check(!old());selected.Select(a);Check(!old(),"A-B-A cannot resurrect old grant");
        host.BeforeStop=()=>Check(!old());await routing.PollAsync();Check(host.Activations==2&&host.Grant!());
        var active=host.Grant!;catalog.Rows=[new(b,"4.1.10.27")];host.BeforeStop=()=>Check(!active());await routing.PollAsync();Check(!active()&&host.Activations==2);
        catalog.Rows=[new(a,"4.1.10.27"),new(b,"4.1.10.27")];host.BeforeStop=null;await routing.PollAsync();Check(host.Activations==3&&host.Grant!());
        provider.Key=null;await routing.PollAsync();Check(!host.Grant!()); // Process choice is never login proof.
        provider.Key=key;provider.OnIdentify=()=>selected.Select(b);await routing.PollAsync();Check(host.Activations==3&&!host.Grant!(),"selection changed while identifying");
        provider.OnIdentify=null;await routing.PollAsync();Check(host.Activations==4&&host.Grant!());
        var last=host.Grant!;selected.Select(a);host.FailStop=true;await routing.PollAsync();Check(!last()&&host.Activations==4);
        routing.Shutdown();Check(!last());
        catalog.Fail=true;bool failed=false;try{await selected.RefreshAsync();}catch(InvalidOperationException){failed=true;}Check(failed&&selected.Clients.Count==0&&!selected.IsSelected(a));
        return checks;
    }
    private sealed class Catalog:IWeChatClientCatalog
    {
        public IReadOnlyList<WeChatClientInfo> Rows=[];public bool Fail;
        public Task<IReadOnlyList<WeChatClientInfo>> ListAsync(CancellationToken token=default){token.ThrowIfCancellationRequested();if(Fail)throw new InvalidOperationException("Synthetic enumeration failure");return Task.FromResult(Rows);}
    }
    private sealed class Accounts:IWeChatAccountProvider
    {
        public AccountKey? Key;public Action? OnIdentify;
        public Task<AccountKey?> IdentifyAsync(WeChatProcess process,CancellationToken token){OnIdentify?.Invoke();return Task.FromResult(Key);}
        public bool IsCurrent(AccountLease lease)=>Key==lease.Account;
    }
    private sealed class Host:IAccountSessionHost
    {
        public int Activations;public bool FailStop;public Func<bool>? Grant;public Action? BeforeStop;
        public Task SuspendAsync(CancellationToken token){BeforeStop?.Invoke();if(FailStop)throw new InvalidOperationException("Synthetic stop failure");return Task.CompletedTask;}
        public Task ActivateAsync(AccountLease lease,Func<bool> grant,CancellationToken token){Grant=grant;Activations++;return Task.CompletedTask;}
        public void ShowIdentityStatus(string detail){}
    }
}
