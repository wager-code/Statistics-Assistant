using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.IO.MemoryMappedFiles;
using HookSdkConnectionProbe;

// Autonomous development authorization covers this staged callback initialization test.
// Connection-only never attaches. Attachment mode requires a parent-verified PID/start time/profile and explicit phase command.
bool originalDemoIpc = args.Length == 9 && args[0] == "--attach-metadata-ipc";
bool attachmentMode = args.Length == 9 && (args[0] == "--attach-metadata-only" || originalDemoIpc);
if (!attachmentMode && (args.Length != 4 || args[0] != "--connection-only")) return 2;
string reportPath = Path.GetFullPath(args[^2]), stopPath = Path.GetFullPath(args[^1]);
foreach (var path in new[] { reportPath, stopPath })
{
    var relative = Path.GetRelativePath(AppContext.BaseDirectory, path);
    if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) return 2;
}
using var report = new StreamWriter(new FileStream(reportPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
void Stage(string stage, object? detail = null) => report.WriteLine(JsonSerializer.Serialize(new { At = DateTimeOffset.Now, Stage = stage, Detail = detail }));
var sdk = new NativeSdk();
var attachment = attachmentMode ? new MetadataAttachment(args) : null;
MemoryMappedFile? ipc = null;
MemoryMappedViewAccessor? ipcView = null;
int connects = 0, receives = 0, closes = 0, invalidLengths = 0, activeCallbacks = 0;
bool loaded = false, initAttempted = false, initialized = false, cleanupReturned = false, cleanupSucceeded = false, released = false;
bool ipcCreated = false, ipcInitialized = false;
string? error = null;
ConnectionCallback connected = client => { Interlocked.Increment(ref activeCallbacks); try { Interlocked.Increment(ref connects); attachment?.Connected(client); } catch { Interlocked.Increment(ref invalidLengths); } finally { Interlocked.Decrement(ref activeCallbacks); } };
ConnectionCallback closed = client => { Interlocked.Increment(ref activeCallbacks); try { Interlocked.Increment(ref closes); } finally { Interlocked.Decrement(ref activeCallbacks); } };
ReceiveCallback receive = (client, pointer, length) =>
{
    Interlocked.Increment(ref activeCallbacks);
    try
    {
        Interlocked.Increment(ref receives);
        if (pointer == IntPtr.Zero || length < 0 || length > 262144) Interlocked.Increment(ref invalidLengths);
        // Connection-only never dereferences a pointer. Attachment parses routing metadata only, never message body strings.
        attachment?.Receive(client, pointer, length);
    }
    finally { Interlocked.Decrement(ref activeCallbacks); }
};
try
{
    Stage("Started", new { PointerBytes = IntPtr.Size, Mode = attachmentMode ? "TargetAttachment_MetadataOnly" : "ConnectionOnly_CountsOnly" });
    NativeSdk.SetErrorMode(0x0001 | 0x0002 | 0x8000);
    if (originalDemoIpc)
    {
        // Public original-demo IPC initialization. Do not open or overwrite an existing named object.
        // Its internal SDK purpose is not independently audited; no login/credential data is used.
        ipc = MemoryMappedFile.CreateNew("windows_shell_global__", 33, MemoryMappedFileAccess.ReadWrite);
        ipcCreated = true;
        ipcView = ipc.CreateViewAccessor(0, 33, MemoryMappedFileAccess.ReadWrite);
        var marker = Encoding.ASCII.GetBytes("3101b223dca7715b0154924f0eeeee20");
        ipcView.WriteArray(0, marker, 0, marker.Length); ipcView.Write(32, (byte)0); ipcView.Flush();
        ipcInitialized = true;
        Stage("OriginalDemoIpcInitialized", new { Capacity = 33, FreshObjectOnly = true });
    }
    sdk.Load(args[1]); loaded = true; Stage("LoaderLoaded");
    var useUtf8 = sdk.Entry<NoArguments>(0xC680);
    var init = sdk.Entry<InitializeSocket>(0xB080);
    var destroy = sdk.Entry<NoArguments>(0xC540);
    Stage("CandidateRegionsVerified");
    if (!useUtf8()) throw new InvalidOperationException("UseUtf8ReturnedFalse");
    Stage("Utf8ModeSet");
    initAttempted = true;
    Stage("SocketInitializationStarting");
    initialized = init(Marshal.GetFunctionPointerForDelegate(connected), Marshal.GetFunctionPointerForDelegate(receive), Marshal.GetFunctionPointerForDelegate(closed));
    Stage("SocketInitializationReturned", new { Succeeded = initialized });
    if (!initialized) throw new InvalidOperationException("SocketInitializationReturnedFalse");
    Stage("AwaitingParentInspection");
    if (attachment != null) attachment.Run(sdk, stopPath, Stage);
    else
    {
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (DateTime.UtcNow < deadline && !File.Exists(stopPath)) Thread.Sleep(100);
    }
}
catch (Exception ex)
{
    error = $"0x{ex.HResult:X8}";
    Stage("Failed", new { ErrorCode = error, Reason = ex.GetType() == typeof(InvalidOperationException) ? ex.Message : ex.GetType().Name });
}
finally
{
    if (loaded && initAttempted)
    {
        try
        {
            Stage("DestroyStarting");
            cleanupSucceeded = sdk.Entry<NoArguments>(0xC540)(); cleanupReturned = true;
            Stage("DestroyReturned", new { Succeeded = cleanupSucceeded, ActiveCallbacks = Volatile.Read(ref activeCallbacks) });
        }
        catch (Exception ex) { error = $"0x{ex.HResult:X8}"; Stage("DestroyFailed", new { ErrorCode = error }); }
    }
    if (loaded && (!initAttempted || cleanupSucceeded) && Volatile.Read(ref activeCallbacks) == 0)
    {
        try { sdk.Release(); released = true; Stage("LoaderReleaseReturned"); }
        catch (Exception ex) { error = $"0x{ex.HResult:X8}"; Stage("ReleaseFailed", new { ErrorCode = error }); }
    }
    GC.KeepAlive(connected); GC.KeepAlive(receive); GC.KeepAlive(closed);
    ipcView?.Dispose(); ipc?.Dispose();
}
Stage("Completed", new { Initialized = initialized, DestroyReturned = cleanupReturned, DestroySucceeded = cleanupSucceeded,
    LoaderReleaseReturned = released, ConnectCallbacks = connects, ReceiveCallbacks = receives, CloseCallbacks = closes,
    InvalidLengths = invalidLengths, ErrorCode = error, MetadataPointerReadEnabled = attachmentMode,
    CallbackPayloadDereferenced = attachment?.CopiedMetadataFrames > 0,
    Attachment = attachment?.Summary(), OriginalDemoIpcRequested = originalDemoIpc,
    OriginalDemoIpcCreated = ipcCreated, OriginalDemoIpcInitialized = ipcInitialized,
    MessageTextRead = false, RealGroupReceptionVerified = false });
return initialized && cleanupSucceeded && released && error == null ? 0 : 4;
