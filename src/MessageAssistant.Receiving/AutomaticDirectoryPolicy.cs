namespace MessageAssistant.Receiving;

// Polling may run every two seconds. Only a safely restored, idle reader is
// retried automatically; ABI/permission/cleanup failures require a manual retry.
public sealed class AutomaticDirectoryPolicy
{
    private (int Pid, long Started)? attempted;
    private int idleRetries;
    public DateTimeOffset? NextAttemptAt {get;private set;}
    public bool TryBegin(int pid, long started, bool busy,DateTimeOffset? at=null,bool manual=false)
    {
        if(pid<=0||started<=0||busy)return false;
        if(!manual&&attempted==(pid,started)&&(NextAttemptAt is null||(at??DateTimeOffset.UtcNow)<NextAttemptAt))return false;
        if(manual||attempted!=(pid,started))idleRetries=0;
        attempted = (pid, started);
        NextAttemptAt=null;
        return true;
    }
    public void Complete(int pid,long started,bool confirmed,bool safelyIdle,DateTimeOffset at)
    {
        if(attempted!=(pid,started))return;
        if(confirmed){idleRetries=0;NextAttemptAt=at+TimeSpan.FromMinutes(15);return;}
        NextAttemptAt=safelyIdle&&idleRetries<3?at+TimeSpan.FromMinutes(new[]{1,5,15}[idleRetries++]):null;
    }
}
