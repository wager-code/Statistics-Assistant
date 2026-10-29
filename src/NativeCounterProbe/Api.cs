using System.Runtime.InteropServices;

namespace NativeCounterProbe;
internal static class Api
{
 [StructLayout(LayoutKind.Sequential)]internal struct MemoryRegion {public IntPtr BaseAddress,AllocationBase;public uint AllocationProtect;public ushort PartitionId;public UIntPtr RegionSize;public uint State,Protect,Type;}
 [DllImport("kernel32.dll",SetLastError=true)]internal static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
 [DllImport("kernel32.dll",SetLastError=true)]internal static extern bool CloseHandle(IntPtr handle);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]internal static extern IntPtr GetModuleHandle(string name);
 [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]internal static extern IntPtr GetProcAddress(IntPtr module,string name);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]internal static extern uint GetModuleFileName(IntPtr module,System.Text.StringBuilder path,int size);
 [DllImport("kernel32.dll")]internal static extern UIntPtr VirtualQuery(IntPtr address,out MemoryRegion info,UIntPtr size);
 [DllImport("kernel32.dll",SetLastError=true)]internal static extern IntPtr VirtualAllocEx(IntPtr process,IntPtr address,UIntPtr size,uint type,uint protect);
 [DllImport("kernel32.dll",SetLastError=true)]internal static extern bool VirtualFreeEx(IntPtr process,IntPtr address,UIntPtr size,uint type);
 [DllImport("kernel32.dll",SetLastError=true)]private static extern bool ReadProcessMemory(IntPtr process,IntPtr address,byte[] bytes,UIntPtr size,out UIntPtr read);
 [DllImport("kernel32.dll",SetLastError=true)]private static extern bool WriteProcessMemory(IntPtr process,IntPtr address,byte[] bytes,UIntPtr size,out UIntPtr written);
 [DllImport("kernel32.dll",SetLastError=true)]private static extern IntPtr CreateRemoteThread(IntPtr process,IntPtr attributes,UIntPtr stack,IntPtr entry,IntPtr argument,uint flags,out uint id);
 [DllImport("kernel32.dll")]private static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
 [DllImport("kernel32.dll",SetLastError=true)]private static extern bool GetExitCodeThread(IntPtr thread,out uint code);
 internal static byte[] Read(IntPtr process,IntPtr address,int size) {var data=new byte[size];if(!ReadProcessMemory(process,address,data,(UIntPtr)size,out var read)||read.ToUInt64()!=(ulong)size)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());return data;}
 internal static void Write(IntPtr process,IntPtr address,byte[] data) {if(!WriteProcessMemory(process,address,data,(UIntPtr)data.Length,out var written)||written.ToUInt64()!=(ulong)data.Length)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());}
 internal static uint Call(IntPtr process,IntPtr entry,IntPtr argument) {
  IntPtr thread=CreateRemoteThread(process,IntPtr.Zero,UIntPtr.Zero,entry,argument,0,out _);
  if(thread==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
  try {if(WaitForSingleObject(thread,15000)!=0)throw new InvalidOperationException("OwnRemoteCallTimeout_NoTargetThreadTerminated");if(!GetExitCodeThread(thread,out uint code))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());return code;}finally{CloseHandle(thread);}
 }
}
