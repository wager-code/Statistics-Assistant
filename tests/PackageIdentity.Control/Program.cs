using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

uint length=0;
int result=PackageIdentity.GetCurrentPackageFullName(ref length,null);
string? identity=null;
if(result==122) {
 var buffer=new StringBuilder((int)length);
 result=PackageIdentity.GetCurrentPackageFullName(ref length,buffer);
 if(result==0)identity=buffer.ToString();
}
Console.WriteLine(JsonSerializer.Serialize(new { PackageQueryResult=result,PackageIdentity=identity,NotificationFeaturePresent=false,WeChatAccess=false }));
return result==0?0:1;
internal static class PackageIdentity {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
 internal static extern int GetCurrentPackageFullName(ref uint length,StringBuilder? name);
}
