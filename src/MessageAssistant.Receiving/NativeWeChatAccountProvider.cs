using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

public static class AccountIdentityProfile
{
    // 2026-11-01: verified logout, same-account login and A -> B -> A on the
    // exact signed 4.1.10.27 build. This is a local workspace identity, not an
    // official permanent account ID. The child still verifies every candidate.
    // No UI setting or local JSON can change this compiled release boundary.
    public static bool RuntimeValidated=>true;
}
public sealed class NativeWeChatAccountProvider(string? directory=null) : IWeChatAccountProvider
{
    private (WeChatProcess Process,AccountKey Key,string Cookie,long Base)? current;
    private (WeChatProcess Process,AccountKey Key,string Cookie)? pending;
    public async Task<AccountKey?> IdentifyAsync(WeChatProcess process,CancellationToken token)
    {
        if(!AccountIdentityProfile.RuntimeValidated){current=null;return null;}
        try{
            var sample=await AccountProbeRunner.ReadAsync(directory??AppContext.BaseDirectory,process,token);
            if(!sample.IsCandidate||sample.ProfileCookie is null){current=null;pending=null;return null;}
            var next=(process,sample.DirectoryKey!,sample.ProfileCookie);
            if(pending!=next){pending=next;current=null;return null;}
            current=(process,sample.DirectoryKey!,sample.ProfileCookie,sample.ModuleBase);return sample.DirectoryKey;
        }catch{current=null;pending=null;throw;}
    }
    public bool IsCurrent(AccountLease lease)=>AccountIdentityProfile.RuntimeValidated&&current is{} value&&value.Process==lease.Process&&value.Key==lease.Account&&WeChatAccountProbe.CookieStillMatches(value.Process,value.Base,value.Cookie);
}
