using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

public interface IWeChatAccountProvider
{
    // Null means unconfirmed (including logged out, ambiguous or unavailable).
    // Implementations must not infer login identity from PID, a nickname or groups.
    Task<AccountKey?> IdentifyAsync(WeChatProcess process,CancellationToken token);
    bool IsCurrent(AccountLease lease);
}
public sealed record AccountLease(AccountKey Account,WeChatProcess Process,long Generation);

// The UI cannot carry a grant over to a different process/account generation.
// This is the account workflow boundary. The production provider's exact client
// profile was live-validated on 2026-11-01; each new login still needs a fresh lease.
public sealed class AccountBinding
{
    private long generation;
    public AccountLease? Current {get;private set;}
    public AccountLease? Observe(WeChatProcess process,AccountKey? account)
    {
        if(process.Pid<=0||process.Started<=0)throw new ArgumentException("客户端进程身份无效。");
        if(account is null){if(Current!=null){generation=checked(generation+1);Current=null;}return null;}
        if(Current is{} same&&same.Account==account&&same.Process==process)return same;
        generation=checked(generation+1);return Current=new(account,process,generation);
    }
    public bool IsCurrent(AccountLease lease)=>Current!=null&&Current==lease;
}
