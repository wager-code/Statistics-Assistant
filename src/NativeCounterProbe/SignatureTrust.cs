using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace NativeCounterProbe;
internal static class SignatureTrust
{
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]private struct TrustFile {public uint Size;public IntPtr Path,File,Subject;}
 [StructLayout(LayoutKind.Sequential)]private struct TrustData {public uint Size;public IntPtr Callback,Sip;public uint UI,Revocation,Choice;public IntPtr File;public uint StateAction;public IntPtr State,Url;public uint Flags,Context;public IntPtr Signature;}
 [DllImport("wintrust.dll",ExactSpelling=true)]private static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
 public static bool IsTencentSigned(string path) {
  IntPtr text=Marshal.StringToCoTaskMemUni(path),file=Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
  try {
   Marshal.StructureToPtr(new TrustFile{Size=(uint)Marshal.SizeOf<TrustFile>(),Path=text},file,false);
   var data=new TrustData{Size=(uint)Marshal.SizeOf<TrustData>(),UI=2,Choice=1,File=file,Flags=0x1000};
   var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");if(WinVerifyTrust(new IntPtr(-1),ref action,ref data)!=0)return false;
   using var certificate=X509Certificate.CreateFromSignedFile(path);return certificate.Subject.Contains("Tencent",StringComparison.OrdinalIgnoreCase);
  }finally{Marshal.FreeCoTaskMem(text);Marshal.FreeHGlobal(file);}
 }
}
