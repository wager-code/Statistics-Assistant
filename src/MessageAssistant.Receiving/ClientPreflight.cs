using System.Diagnostics;
using System.Security.Cryptography;

namespace MessageAssistant.Receiving;

public sealed record ClientPreflightResult(string[] ObservedVersions,int MetadataErrors,bool ExactClientBuildFound)
{
    public bool RealReceptionReady=>false; // Not user-editable. Only real ABI/group/recovery validation can enable a future provider.
    public string Description=>ObservedVersions.Length==0 ? "未找到可核验的微信客户端，请先启动微信。" :
        $"检测到微信 {string.Join("、",ObservedVersions)}。"+(ExactClientBuildFound ? "目标版本与文件指纹一致；原生接收入口和恢复尚待本机实测。" : ObservedVersions.Contains(ClientProfile.Version) ? "版本号一致，但文件指纹与参考版本不同，读取未启用。" : "当前原生研究参考版本为4.1.10.27，需要完成版本适配验证。");
}
public static class ClientPreflight
{
    public static ClientPreflightResult Inspect()
    {
        var versions=new HashSet<string>(StringComparer.Ordinal);int errors=0;bool exact=false;
        foreach(var process in Process.GetProcessesByName("Weixin")) using(process) {
            try { foreach(ProcessModule module in process.Modules) if(module.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase)) {
                string version=module.FileVersionInfo.FileVersion??"未知";versions.Add(version);
                if(version==ClientProfile.Version) {using var file=File.Open(module.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);exact|=Convert.ToHexString(SHA256.HashData(file))==ClientProfile.DllSha256;}
            }} catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { errors++; }
        }
        return new(versions.Order().ToArray(),errors,exact);
    }
}
