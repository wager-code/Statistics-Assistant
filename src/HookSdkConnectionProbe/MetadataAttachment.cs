using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace HookSdkConnectionProbe;

internal sealed class MetadataAttachment
{
    private readonly string helperPath, clientDllPath, groupName;
    private readonly int targetPid;
    private readonly long targetStart;
    private int trustedClient, candidateClient, candidateConnections, peerWindowPid, statusResponses, stopRequested, querySent, groupMatches, textFrames, packets, copiedFrames, invalidFrames;
    private string? roomId;
    public MetadataAttachment(string[] args)
    { helperPath = args[2]; targetPid = int.Parse(args[3]); targetStart = long.Parse(args[4]); clientDllPath = args[5]; groupName = args[6]; }

    public void Connected(int client)
    {
        if (client == 0) return;
        Interlocked.Increment(ref candidateConnections);
        int previous = Interlocked.CompareExchange(ref candidateClient, client, 0);
        if (previous != 0 && previous != client) Volatile.Write(ref stopRequested, 1);
        // Some native IPC SDKs use a peer HWND as the callback handle. This is metadata inspection only.
        GetWindowThreadProcessId(new IntPtr(client), out uint owner);
        Volatile.Write(ref peerWindowPid, checked((int)owner));
        if (owner == targetPid) Interlocked.CompareExchange(ref trustedClient, client, 0);
    }

    public void Receive(int client, IntPtr pointer, int length)
    {
        try
        {
            Interlocked.Increment(ref packets);
            if (pointer == IntPtr.Zero || length <= 0 || length > 262144) { Interlocked.Increment(ref invalidFrames); return; }
            var bytes = new byte[length]; Marshal.Copy(pointer, bytes, 0, length);
            Interlocked.Increment(ref copiedFrames);
            var frame = SdkMetadataDecoder.TrimTerminator(bytes);
            if (!SdkMetadataDecoder.Envelope(frame, out int type, out int start, out int size)) { Interlocked.Increment(ref invalidFrames); return; }
            var data = frame.Slice(start, size);
            if (type == 11028 && client == Volatile.Read(ref candidateClient))
                Interlocked.Increment(ref statusResponses); // Skip every personal-profile field.
            if (type is 11024 or 11025)
            {
                if (SdkMetadataDecoder.ProcessId(data) == targetPid && client != 0)
                {
                    int previous = Interlocked.CompareExchange(ref trustedClient, client, 0);
                    if (previous != 0 && previous != client) Volatile.Write(ref stopRequested, 1);
                }
                return;
            }
            if (client != Volatile.Read(ref trustedClient) || client == 0) return;
            if (type is 11026 or 11027) { Volatile.Write(ref stopRequested, 1); return; }
            if (type == 11031 && Volatile.Read(ref querySent) == 1)
            {
                var group = SdkMetadataDecoder.ResolveGroup(data, groupName);
                Volatile.Write(ref roomId, group.RoomId); Volatile.Write(ref groupMatches, group.Matches);
            }
            if (type == 11046 && Volatile.Read(ref roomId) is string id && SdkMetadataDecoder.IsTargetText(data, id))
                Interlocked.Increment(ref textFrames);
        }
        catch { Interlocked.Increment(ref invalidFrames); } // Never unwind into SDK; never log payload/exception text.
    }

    public void Run(NativeSdk sdk, string controlPath, Action<string, object?> stage)
    {
        var until = DateTime.UtcNow.AddSeconds(6);
        while (DateTime.UtcNow < until && Command(controlPath) == null) Thread.Sleep(100);
        if (Command(controlPath) != "allow-attach") throw new InvalidOperationException("ParentDidNotAllowAttachment");
        VerifyTarget(inspectBinary: true);
        using var helper = File.Open(helperPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA256.HashData(helper)) != "84CDCA4854798F8481AED7CFF156D453189DB876BCED2515B08F455DE7DC461C")
            throw new InvalidOperationException("HelperFingerprintMismatch");
        var inject = sdk.Entry<InjectPid>(0xB750);
        var send = sdk.Entry<SendControl>(0xAF90);
        var nativePath = Marshal.StringToCoTaskMemUTF8(Path.GetFullPath(helperPath));
        uint result;
        try { stage("TargetInjectionStarting", new { TargetProcessId = targetPid }); result = inject((uint)targetPid, nativePath); }
        finally { Marshal.FreeCoTaskMem(nativePath); }
        stage("TargetInjectionReturned", new { ReturnValue = result, TargetProcessId = targetPid });
        if (result != targetPid) throw new InvalidOperationException("InjectionResultDidNotMatchTargetPid");
        if (Volatile.Read(ref trustedClient) == 0)
        {
            WaitFor(() => Volatile.Read(ref candidateClient) != 0, 2, controlPath);
            if (Volatile.Read(ref candidateConnections) == 1 && Volatile.Read(ref candidateClient) != 0)
            {
                // Diagnostic only: a fixed read-only account-state request. Its profile contents are never decoded.
                var status = Marshal.StringToCoTaskMemUTF8("{\"type\":11028,\"data\":{}}");
                bool requestAccepted;
                try { requestAccepted = send(unchecked((uint)Volatile.Read(ref candidateClient)), status); }
                finally { Marshal.FreeCoTaskMem(status); }
                stage("ReadOnlyStatusQueryReturned", new { Accepted = requestAccepted, PersonalFieldsDecoded = false });
            }
        }
        if (!WaitFor(() => Volatile.Read(ref trustedClient) != 0, 6, controlPath)) throw new InvalidOperationException("TargetPidHandshakeNotVerified");
        stage("TargetPidHandshakeVerified", new { TargetProcessId = targetPid });
        Interlocked.Exchange(ref querySent, 1);
        // Fixed read-only group-identity command. No general SDK command or message-send surface.
        var request = Marshal.StringToCoTaskMemUTF8("{\"type\":11031,\"data\":{\"detail\":0}}");
        bool accepted;
        try { accepted = send(unchecked((uint)Volatile.Read(ref trustedClient)), request); }
        finally { Marshal.FreeCoTaskMem(request); }
        stage("GroupIdentityQueryReturned", new { Accepted = accepted });
        if (!accepted || !WaitFor(() => Volatile.Read(ref groupMatches) > 0, 8, controlPath))
            throw new InvalidOperationException("TargetGroupIdentityNotResolved");
        if (Volatile.Read(ref groupMatches) != 1 || Volatile.Read(ref roomId) == null)
            throw new InvalidOperationException("TargetGroupNameAmbiguous");
        stage("ExactTargetGroupBound", new { Matches = 1, MessageBodyMaterialized = false });
        WaitFor(() => false, 4, controlPath);
    }
    public object Summary() => new { TargetPidVerified = Volatile.Read(ref trustedClient) != 0,
        CandidateConnections = Volatile.Read(ref candidateConnections), CandidateClientEqualsTargetPid = Volatile.Read(ref candidateClient) == targetPid,
        PeerWindowOwnerPidMatchesTarget = Volatile.Read(ref peerWindowPid) == targetPid, ReadOnlyStatusResponses = Volatile.Read(ref statusResponses),
        GroupMatches = Volatile.Read(ref groupMatches), ExactGroupBound = Volatile.Read(ref roomId) != null,
        PacketCount = Volatile.Read(ref packets), CopiedMetadataFrames = CopiedMetadataFrames, InvalidFrames = Volatile.Read(ref invalidFrames),
        TargetTextRoutingFrames = Volatile.Read(ref textFrames), MessageBodyMaterialized = false };
    public int CopiedMetadataFrames => Volatile.Read(ref copiedFrames);
    private bool WaitFor(Func<bool> ready, int seconds, string controlPath)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline && Volatile.Read(ref stopRequested) == 0 && Command(controlPath) != "stop")
        { VerifyTarget(); if (ready()) return true; Thread.Sleep(100); }
        return false;
    }
    private void VerifyTarget(bool inspectBinary = false)
    {
        using var process = Process.GetProcessById(targetPid);
        if (process.HasExited || process.ProcessName != "Weixin" || process.StartTime.ToUniversalTime().Ticks != targetStart)
            throw new InvalidOperationException("TargetProcessIdentityChanged");
        if (inspectBinary)
        {
            using var file = File.Open(clientDllPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (Convert.ToHexString(SHA256.HashData(file)) != "73890EDB8EFACADA743FD8ACCC5D86A64FB9613EBC9CB2289A073AF49755074D")
                throw new InvalidOperationException("TargetClientFingerprintMismatch");
        }
    }
    internal static string? Command(string path)
    { try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; } catch (IOException) { return null; } }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
}
[UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate uint InjectPid(uint pid, IntPtr utf8HelperPath);
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
[return: MarshalAs(UnmanagedType.Bool)] internal delegate bool SendControl(uint client, IntPtr fixedReadOnlyCommand);
