using System.Diagnostics;
using System.Text;
using MessageAssistant.Core;
using MessageAssistant.Receiving;

internal static class AccountRoutingTests
{
    public static async Task<int> RunAsync()
    {
        int checks=0;void Check(bool value){if(!value)throw new InvalidOperationException("Synthetic account routing check failed");checks++;}
        var a=AccountKey.FromStableIdentity("wxid_fixture_a");var b=AccountKey.FromStableIdentity("wxid_fixture_b");
        Check(ContactHandleMetadata.KeyFromContactPath(@"C:\xwechat_files\wxid_fixture_a\db_storage\contact\contact.db")==a);
        Check(ContactHandleMetadata.KeyFromContactPath(@"\\?\D:\custom\wxid_fixture_b\DB_STORAGE\CONTACT\CONTACT.DB")==b);
        foreach(string invalid in new[]{@"C:\wxid_fixture_a\db_storage\message\message_0.db",@"C:\nick\db_storage\contact\contact.db",@"C:\wxid_fixture_a\db_storage\contact\contact.db-wal",@"C:\wxid_fixture_a\db_storage\contact\contact_fts.db",@"C:\wxid_fixture_a\contact.db"})Check(ContactHandleMetadata.KeyFromContactPath(invalid)==null);
        var field=new byte[32];Encoding.ASCII.GetBytes("mutable_alias").CopyTo(field,0);
        var cookie=WeChatAccountProbe.ProfileCookie(field,0x10000);Check(cookie!=null&&cookie==WeChatAccountProbe.ProfileCookie(field,0x10000));
        Check(cookie!=WeChatAccountProbe.ProfileCookie(field,0x10008));Check(WeChatAccountProbe.ProfileCookie(Enumerable.Repeat((byte)65,32).ToArray(),0x10000)==null);
        field[0]=0xff;Check(WeChatAccountProbe.ProfileCookie(field,0x10000)==null);
        WeChatAccountProbe.Snapshot Positive(AccountKey key)=>new(key,new string(key==a?'A':'B',64),true,true,1,true);
        var roundtrip=System.Text.Json.JsonSerializer.Deserialize<WeChatAccountProbe.Snapshot>(System.Text.Json.JsonSerializer.Serialize(Positive(a)));
        Check(roundtrip?.DirectoryKey==a&&roundtrip.IsCandidate);Check(!(Positive(a) with{ContactDirectories=2}).IsCandidate);
        var empty=new WeChatAccountProbe.Snapshot(null,null,false,false,0,true);
        var validation=new AccountValidation();validation.Observe(Positive(a));Check(!validation.InitialObserved);validation.Observe(Positive(a));Check(validation.InitialObserved&&!validation.Complete);
        validation.Observe(Positive(b));validation.Observe(Positive(b));Check(!validation.OtherAccountObserved&&!validation.LogoutObserved);
        validation.Observe(empty);Check(!validation.LogoutObserved);validation.Observe(empty);Check(validation.LogoutObserved);validation.Observe(Positive(a));validation.Observe(Positive(a));Check(validation.SameAccountReturned&&!validation.Complete);
        validation.Observe(Positive(b));validation.Observe(Positive(b));Check(!validation.OtherAccountObserved);
        validation.Observe(empty);validation.Observe(empty);validation.Observe(Positive(b));validation.Observe(Positive(b));Check(validation.OtherAccountObserved&&!validation.OriginalAccountReturned);
        validation.Observe(Positive(a));validation.Observe(Positive(a));Check(!validation.OriginalAccountReturned);
        validation.Observe(empty);validation.Observe(empty);validation.Observe(Positive(a));validation.Observe(Positive(a));Check(validation.Complete);
        var incomplete=new AccountValidation();incomplete.Observe(Positive(a));incomplete.Observe(Positive(a));incomplete.Observe(empty with{Complete=false});Check(!incomplete.LogoutObserved);
        var interrupted=new AccountValidation();interrupted.Observe(Positive(a));interrupted.BreakContinuity();interrupted.Observe(Positive(a));Check(!interrupted.InitialObserved);interrupted.Observe(Positive(a));Check(interrupted.InitialObserved);
        interrupted.Observe(empty);interrupted.BreakContinuity();interrupted.Observe(empty);Check(!interrupted.LogoutObserved);
        interrupted.Observe(Positive(a) with{ProfileCookie=new string('B',64)});interrupted.Observe(empty);Check(!interrupted.LogoutObserved);
        var changing=new AccountValidation();changing.Observe(Positive(a));changing.Observe(Positive(a) with{ProfileCookie=new string('B',64)});Check(!changing.InitialObserved);
        changing.Observe(Positive(a) with{ProfileCookie=new string('B',64)},new(42,100));Check(!changing.InitialObserved);changing.Observe(Positive(a) with{ProfileCookie=new string('B',64)},new(42,200));Check(!changing.InitialObserved);
        changing.Observe(Positive(a) with{ProfileCookie=new string('B',64)},new(42,200));Check(changing.InitialObserved);
        var wrongOrder=new AccountValidation();wrongOrder.Observe(Positive(a));wrongOrder.Observe(Positive(a));wrongOrder.Observe(empty);wrongOrder.Observe(empty);
        wrongOrder.Observe(Positive(b));wrongOrder.Observe(Positive(b));wrongOrder.Observe(Positive(a));wrongOrder.Observe(Positive(a));Check(!wrongOrder.SameAccountReturned&&!wrongOrder.OtherAccountObserved);
        wrongOrder.Observe(empty);wrongOrder.Observe(empty);wrongOrder.Observe(Positive(a));wrongOrder.Observe(Positive(a));Check(wrongOrder.SameAccountReturned);
        wrongOrder.Observe(empty);wrongOrder.Observe(empty);wrongOrder.Observe(Positive(a));wrongOrder.Observe(Positive(a));wrongOrder.Observe(Positive(b));wrongOrder.Observe(Positive(b));Check(!wrongOrder.OtherAccountObserved);
        wrongOrder.Observe(empty);wrongOrder.Observe(empty);wrongOrder.Observe(Positive(b));wrongOrder.Observe(Positive(b));Check(wrongOrder.OtherAccountObserved&&!wrongOrder.Complete);
        var collision=new AccountValidation();collision.Observe(Positive(a));collision.Observe(Positive(a));collision.Observe(empty);collision.Observe(empty);collision.Observe(Positive(a));collision.Observe(Positive(a));collision.Observe(empty);collision.Observe(empty);
        collision.Observe(Positive(b) with{ProfileCookie=new string('A',64)});collision.Observe(Positive(b) with{ProfileCookie=new string('A',64)});Check(collision.CookieConflictObserved&&!collision.OtherAccountObserved&&!collision.Complete&&collision.Phase=="UnsafeAccountGuard");
        var returnCollision=new AccountValidation();foreach(var sample in new[]{Positive(a),Positive(a),empty,empty,Positive(a),Positive(a),empty,empty,Positive(b),Positive(b),empty,empty,Positive(a) with{ProfileCookie=new string('B',64)},Positive(a) with{ProfileCookie=new string('B',64)}})returnCollision.Observe(sample);
        Check(returnCollision.OtherAccountObserved&&returnCollision.CookieConflictObserved&&!returnCollision.OriginalAccountReturned&&!returnCollision.Complete);

        var client=new Clients();var provider=new Accounts();var host=new Host();var routing=new AccountSessionCoordinator(client,provider,host);
        await routing.PollAsync();Check(host.Activations==0);
        client.Current=new(42,100);provider.Key=a;await routing.PollAsync();Check(host.Activations==1&&host.Trace.SequenceEqual(new[]{"stop","activate"}));
        var old=host.Grant!;Check(old());await routing.PollAsync();Check(host.Activations==1);
        provider.Key=b;host.BeforeStop=()=>Check(!old());await routing.PollAsync();Check(host.Activations==2&&host.Grant!()&&!old());
        var other=host.Grant!;provider.Key=null;host.BeforeStop=()=>Check(!other());await routing.PollAsync();Check(!other()&&host.Activations==2);
        host.BeforeStop=null;provider.Key=a;await routing.PollAsync();Check(host.Activations==3&&host.Grant!());
        host.FailStop=true;provider.Key=b;await routing.PollAsync();Check(host.Activations==3&&!host.Grant!());
        host.FailStop=false;await routing.PollAsync();Check(host.Activations==4&&host.Grant!());
        var final=host.Grant!;routing.Shutdown();Check(!final());await routing.PollAsync();Check(host.Activations==4);
        Check(AccountIdentityProfile.RuntimeValidated);var unconfirmed=new NativeWeChatAccountProvider();Check(!unconfirmed.IsCurrent(new AccountBinding().Observe(new(42,100),a)!));
        string fixture=Path.Combine(Path.GetTempPath(),"AccountHandleFixture-"+Guid.NewGuid().ToString("N"));
        try{
            string path=Path.Combine(fixture,"wxid_only_synthetic_fixture","db_storage","contact","contact.db");Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream=new FileStream(path,FileMode.Create,FileAccess.ReadWrite,FileShare.ReadWrite|FileShare.Delete);stream.Write(Encoding.ASCII.GetBytes("SYNTHETIC FILE, NOT A DATABASE"));stream.Position=4;long length=stream.Length;
            using var own=Process.GetCurrentProcess();var handles=ContactHandleMetadata.Read(own.SafeHandle,CancellationToken.None);
            Check(handles.Candidates.Contains(AccountKey.FromStableIdentity("wxid_only_synthetic_fixture")));Check(stream.Position==4&&stream.Length==length);
        }finally{
            string resolved=Path.GetFullPath(fixture),temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            if(!resolved.StartsWith(temp,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(resolved).StartsWith("AccountHandleFixture-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe handle fixture cleanup");
            if(Directory.Exists(resolved))Directory.Delete(resolved,true);
        }
        return checks;
    }
    private sealed class Clients : IWeChatProcessLocator {public WeChatProcess? Current;public Task<WeChatProcess?> FindAsync(CancellationToken token=default)=>Task.FromResult(Current);}
    private sealed class Accounts : IWeChatAccountProvider
    {
        public AccountKey? Key;
        public Task<AccountKey?> IdentifyAsync(WeChatProcess process,CancellationToken token)=>Task.FromResult(Key);
        public bool IsCurrent(AccountLease lease)=>Key!=null&&Key==lease.Account;
    }
    private sealed class Host : IAccountSessionHost
    {
        public int Activations;public bool FailStop;public Action? BeforeStop;public Func<bool>? Grant;public List<string> Trace=[];
        public Task SuspendAsync(CancellationToken token){BeforeStop?.Invoke();Trace.Add("stop");if(FailStop)throw new InvalidOperationException("Synthetic stop failed");return Task.CompletedTask;}
        public Task ActivateAsync(AccountLease account,Func<bool> guard,CancellationToken token){Trace.Add("activate");Activations++;Grant=guard;return Task.CompletedTask;}
        public void ShowIdentityStatus(string detail){}
    }
}
