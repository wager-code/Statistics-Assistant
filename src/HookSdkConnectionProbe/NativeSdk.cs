using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace HookSdkConnectionProbe;

internal sealed class NativeSdk
{
    private IntPtr module;
    public void Load(string path)
    {
        if (IntPtr.Size != 4) throw new InvalidOperationException("X86Required");
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA256.HashData(file)) != "F442B188BE0D9CD260C3859653910C7DA8C12504A1F248E2FFFE5FC6DDAE0E25")
            throw new InvalidOperationException("LoaderFingerprintMismatch");
        module = NativeLibrary.Load(Path.GetFullPath(path));
    }
    public T Entry<T>(int rva) where T : Delegate
    {
        if (module == IntPtr.Zero) throw new InvalidOperationException("LoaderNotLoaded");
        var address = IntPtr.Add(module, rva);
        var bytes = new byte[64];
        int length = checked((int)VirtualQuery(address, bytes, (UIntPtr)bytes.Length).ToUInt64());
        int stateOffset = length switch { 28 => 16, 32 => 20, _ => throw new InvalidOperationException("UnknownMemoryLayout") };
        uint state = BitConverter.ToUInt32(bytes, stateOffset), protect = BitConverter.ToUInt32(bytes, stateOffset + 4);
        if (BitConverter.ToUInt32(bytes, 4) != unchecked((uint)module.ToInt32()) || state != 0x1000 ||
            (protect & 0x100) != 0 || (protect & 0xff) is not (0x10 or 0x20 or 0x40 or 0x80))
            throw new InvalidOperationException("CandidateRegionNotExecutableInLoader");
        var prefix = new byte[16]; Marshal.Copy(address, prefix, 0, prefix.Length);
        if (prefix.All(b => b is 0 or 0xCC)) throw new InvalidOperationException("CandidateContainsOnlyPadding");
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }
    public void Release() { if (module != IntPtr.Zero) { NativeLibrary.Free(module); module = IntPtr.Zero; } }
    [DllImport("kernel32.dll")] private static extern UIntPtr VirtualQuery(IntPtr address, [Out] byte[] information, UIntPtr length);
    [DllImport("kernel32.dll")] internal static extern uint SetErrorMode(uint mode);
}
[UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate void ConnectionCallback(int client);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate void ReceiveCallback(int client, IntPtr bytes, int length);
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
[return: MarshalAs(UnmanagedType.Bool)] internal delegate bool NoArguments();
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
[return: MarshalAs(UnmanagedType.Bool)] internal delegate bool InitializeSocket(IntPtr connect, IntPtr receive, IntPtr close);
