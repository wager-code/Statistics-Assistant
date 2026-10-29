using System.Runtime.InteropServices;
using System.Text.Json;

namespace NativeCounterProbe;
internal static class SelfCheck
{
 public static int Run() {
  IntPtr process=IntPtr.Zero,buffer=IntPtr.Zero;
  try {
   if(IntPtr.Size!=8||Marshal.SizeOf<Api.MemoryRegion>()!=48)throw new InvalidOperationException("UnexpectedX64MemoryLayout");
   process=Api.OpenProcess(0x0010043a,false,Environment.ProcessId);if(process==IntPtr.Zero)throw new InvalidOperationException("CannotOpenOwnProcess");
   buffer=Api.VirtualAllocEx(process,IntPtr.Zero,(UIntPtr)4,0x3000,0x04);if(buffer==IntPtr.Zero)throw new InvalidOperationException("OwnAllocationFailed");
   byte[] fixture=[1,2,3,4];Api.Write(process,buffer,fixture);if(!Api.Read(process,buffer,4).AsSpan().SequenceEqual(fixture))throw new InvalidOperationException("OwnReadWriteFailed");
   var function=Api.GetProcAddress(Api.GetModuleHandle("kernel32.dll"),"GetCurrentProcessId");
   if(Api.VirtualQuery(function,out var region,(UIntPtr)48)==UIntPtr.Zero||region.AllocationBase==IntPtr.Zero)throw new InvalidOperationException("OwnFunctionOwnerMissing");
   if(Api.Call(process,function,IntPtr.Zero)!=(uint)Environment.ProcessId)throw new InvalidOperationException("OwnThreadAbiMismatch");
   Console.WriteLine(JsonSerializer.Serialize(new{SelfCheckPassed=true,PointerBytes=8,MemoryRegionBytes=48,OwnMemoryRoundTrip=true,OwnThreadAbi=true,WeChatAccessed=false,MessageBodyRead=false}));return 0;
  }catch(Exception ex){Console.Error.WriteLine($"Self-check failed: {ex.GetType().Name} 0x{ex.HResult:X8}");return 4;}
  finally{if(buffer!=IntPtr.Zero&&process!=IntPtr.Zero)Api.VirtualFreeEx(process,buffer,UIntPtr.Zero,0x8000);if(process!=IntPtr.Zero)Api.CloseHandle(process);}
 }
}
