using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

// Evidence only: never enables production reception. Confirmations must be
// consecutive samples from the same client/profile, including the logged-out state.
public sealed class AccountValidation
{
    private AccountKey? baseline;
    private string? baselineCookie,otherCookie;
    private WeChatProcess? baselineProcess,otherProcess;
    private (AccountKey Key,string Cookie,WeChatProcess? Process)? previousCandidate;
    private WeChatProcess? previousEmptyProcess;
    private int confirmations,emptyConfirmations;
    private bool lossObserved;
    public bool InitialObserved=>baseline!=null;
    public bool LogoutObserved {get;private set;}
    public bool SameAccountReturned {get;private set;}
    public bool OtherAccountObserved {get;private set;}
    public bool OriginalAccountReturned {get;private set;}
    public bool CookieConflictObserved {get;private set;}
    public bool Complete=>!CookieConflictObserved&&InitialObserved&&LogoutObserved&&SameAccountReturned&&OtherAccountObserved&&OriginalAccountReturned;
    public string Phase=>CookieConflictObserved?"UnsafeAccountGuard":Complete?"Complete":!InitialObserved?"AwaitInitial":!LogoutObserved?"AwaitLogout":!SameAccountReturned?"AwaitSameAccount":!OtherAccountObserved?"AwaitOtherAccount":"AwaitOriginalAccount";
    public void BreakContinuity(){previousCandidate=null;confirmations=0;emptyConfirmations=0;previousEmptyProcess=null;}
    public void Observe(WeChatAccountProbe.Snapshot sample,WeChatProcess? process=null)
    {
        if(Complete||CookieConflictObserved)return;
        if(sample.Complete&&!sample.ProfilePresent&&!sample.ProfileIdentifierValid&&sample.ProfileCookie is null&&sample.DirectoryKey is null&&sample.ContactDirectories==0){
            previousCandidate=null;confirmations=0;
            if(previousEmptyProcess!=process)emptyConfirmations=0;previousEmptyProcess=process;
            if(++emptyConfirmations>=2&&baseline!=null){lossObserved=true;LogoutObserved=true;}return;
        }
        emptyConfirmations=0;
        if(!sample.IsCandidate){BreakContinuity();return;}
        var account=sample.DirectoryKey!;
        var candidate=(account,sample.ProfileCookie!,process);
        confirmations=previousCandidate==candidate?Math.Min(confirmations+1,2):1;previousCandidate=candidate;if(confirmations<2)return;
        if(baseline==null){baseline=account;baselineCookie=sample.ProfileCookie;baselineProcess=process;return;}
        if(!lossObserved)return;
        if(!SameAccountReturned){if(account==baseline){SameAccountReturned=true;baselineCookie=sample.ProfileCookie;baselineProcess=process;}lossObserved=false;return;}
        if(!OtherAccountObserved){if(account!=baseline){if(baselineProcess==process&&baselineCookie==sample.ProfileCookie)CookieConflictObserved=true;else{OtherAccountObserved=true;otherCookie=sample.ProfileCookie;otherProcess=process;}}lossObserved=false;return;}
        if(account==baseline){if(otherProcess==process&&otherCookie==sample.ProfileCookie)CookieConflictObserved=true;else OriginalAccountReturned=true;lossObserved=false;}
    }
}
