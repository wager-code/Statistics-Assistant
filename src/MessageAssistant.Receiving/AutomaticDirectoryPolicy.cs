namespace MessageAssistant.Receiving;

// A new client process gets one automatic metadata attempt. Waiting, failure or
// an empty result must not repeatedly load the native observer every two seconds.
public sealed class AutomaticDirectoryPolicy
{
    private (int Pid, long Started)? attempted;
    public bool TryBegin(int pid, long started, bool busy)
    {
        if (pid <= 0 || started <= 0 || busy || attempted == (pid, started)) return false;
        attempted = (pid, started);
        return true;
    }
}
