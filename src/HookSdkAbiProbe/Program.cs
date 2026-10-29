using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// User specifically approved this experiment after reading HOOK-DYNAMIC-EXPERIMENT-REVIEW.md.
// Only one exact Loader fingerprint and one original-demo version-query candidate are accepted.
// No injection, callbacks, socket initialization, shared-memory marker or sending API is implemented.
bool selfCheck = args.Length == 2 && args[0] == "--self-check";
if (!selfCheck && (args.Length != 3 || args[0] != "--version-only")) return 2;
var reportPath = Path.GetFullPath(args[^1]);
var relativeReport = Path.GetRelativePath(AppContext.BaseDirectory, reportPath);
if (relativeReport.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relativeReport)) return 2;
using var report = new StreamWriter(new FileStream(reportPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
void Stage(string stage, object? detail = null) => report.WriteLine(JsonSerializer.Serialize(new { At = DateTimeOffset.Now, Stage = stage, Detail = detail }));
var loaded = false;
var executable = false;
var callStarted = false;
var callReturned = false;
var unloaded = false;
string? version = null, error = null;
IntPtr module = IntPtr.Zero, buffer = IntPtr.Zero;
try
{
    Stage("Started", new { PointerBytes = IntPtr.Size, SelfCheck = selfCheck });
    if (IntPtr.Size != 4) throw new InvalidOperationException("X86Required");
    NativeMethods.SetErrorMode(0x0001 | 0x0002 | 0x8000); // Child process only; suppress OS error-box waits.
    var kernel = NativeLibrary.Load("kernel32.dll");
    try
    {
        var pidEntry = NativeLibrary.GetExport(kernel, "GetCurrentProcessId");
        var region = NativeMethods.Query(pidEntry);
        if (!region.IsExecutable) throw new InvalidOperationException("MemoryLayoutSelfCheckFailed");
        var getPid = Marshal.GetDelegateForFunctionPointer<GetPid>(pidEntry);
        if (getPid() != Environment.ProcessId) throw new InvalidOperationException("StdCallSelfCheckFailed");
        Stage("PlatformSelfCheckPassed", new { PointerBytes = IntPtr.Size, region.ReturnedBytes });
    }
    finally { NativeLibrary.Free(kernel); }
    if (selfCheck) { Stage("Completed", new { SelfCheckPassed = true, VendorDllLoaded = false }); return 0; }

    var sdkPath = Path.GetFullPath(args[1]);
    using var sdkFile = File.Open(sdkPath, FileMode.Open, FileAccess.Read, FileShare.Read);
    var fingerprint = Convert.ToHexString(SHA256.HashData(sdkFile));
    if (fingerprint != "F442B188BE0D9CD260C3859653910C7DA8C12504A1F248E2FFFE5FC6DDAE0E25")
        throw new InvalidOperationException("FingerprintMismatch");
    Stage("FingerprintVerified");
    Stage("LoadStarting");
    module = NativeLibrary.Load(sdkPath);
    loaded = true;
    Stage("LoadReturned");
    var entry = IntPtr.Add(module, 0xCB80);
    var candidate = NativeMethods.Query(entry);
    if (!candidate.IsExecutable || candidate.AllocationBase != unchecked((uint)module.ToInt32()))
        throw new InvalidOperationException("CandidateRegionNotVerified");
    var prefix = new byte[16]; Marshal.Copy(entry, prefix, 0, prefix.Length);
    if (prefix.All(b => b is 0 or 0xCC)) throw new InvalidOperationException("CandidateContainsOnlyPadding");
    executable = true;
    Stage("CandidateRegionVerified", new { Rva = "0xCB80", candidate.ReturnedBytes });
    buffer = Marshal.AllocHGlobal(128);
    Marshal.Copy(new byte[128], 0, buffer, 128);
    var query = Marshal.GetDelegateForFunctionPointer<GetVersion>(entry);
    callStarted = true;
    Stage("VersionQueryStarting");
    bool succeeded = query(buffer);
    callReturned = true;
    Stage("VersionQueryReturned", new { Succeeded = succeeded });
    var bytes = new byte[128]; Marshal.Copy(buffer, bytes, 0, bytes.Length);
    int length = Array.IndexOf(bytes, (byte)0);
    if (!succeeded || length <= 0 || length >= 64) throw new InvalidOperationException("NoBoundedVersionResult");
    var text = Encoding.ASCII.GetString(bytes, 0, length);
    if (!Regex.IsMatch(text, @"\A[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+\z"))
        throw new InvalidOperationException("InvalidVersionResult");
    version = text;
}
catch (Exception ex)
{
    error = $"0x{ex.HResult:X8}";
    // Only our controlled validation messages are included; never print vendor exception text.
    Stage("Failed", new { ErrorCode = error, Reason = ex.GetType() == typeof(InvalidOperationException) ? ex.Message : ex.GetType().Name });
}
finally
{
    if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
    if (module != IntPtr.Zero)
    {
        Stage("UnloadStarting");
        try { NativeLibrary.Free(module); unloaded = true; Stage("UnloadReturned"); }
        catch (Exception ex) { error = $"0x{ex.HResult:X8}"; Stage("UnloadFailed", new { ErrorCode = error }); }
    }
}
Stage("Completed", new { Mode = "IsolatedX86SdkVersionQuery", LoaderLoaded = loaded,
    CandidateExecutable = executable, VersionCallStarted = callStarted, VersionCallReturned = callReturned,
    SdkReportedInstalledVersion = version, LoaderUnloaded = unloaded, ErrorCode = error,
    SharedMemoryMarkerCreated = false, InjectionApiCalled = false, MessageCallbackInitialized = false,
    RealMessageReceptionVerified = false });
return version != null && unloaded && error == null ? 0 : 4;

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
[return: MarshalAs(UnmanagedType.Bool)] delegate bool GetVersion(IntPtr buffer);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetPid();
readonly record struct MemoryRegion(uint AllocationBase, uint State, uint Protect, int ReturnedBytes)
{
    public bool IsExecutable => State == 0x1000 && (Protect & 0x100) == 0 && (Protect & 0xff) is 0x10 or 0x20 or 0x40 or 0x80;
}
static class NativeMethods
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr VirtualQuery(IntPtr address, [Out] byte[] information, UIntPtr length);
    [DllImport("kernel32.dll")] internal static extern uint SetErrorMode(uint mode);
    internal static MemoryRegion Query(IntPtr address)
    {
        var bytes = new byte[64];
        int length = checked((int)VirtualQuery(address, bytes, (UIntPtr)bytes.Length).ToUInt64());
        // Fail on unknown layout. Windows' explicit 32-bit form is 28 bytes; allow the partition-field form only by returned length.
        int stateOffset = length switch { 28 => 16, 32 => 20, _ => throw new InvalidOperationException("UnknownMemoryRegionLayout") };
        return new(BitConverter.ToUInt32(bytes, 4), BitConverter.ToUInt32(bytes, stateOffset), BitConverter.ToUInt32(bytes, stateOffset + 4), length);
    }
}
