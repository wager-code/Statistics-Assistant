using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

// Advanced diagnostic cache import. Process matching does not establish an
// account identity, and this path is never used as the live refresh result.
public static class SessionDirectoryCache
{
    public static GroupDirectoryEntry[] Read(string path,AccountKey? expectedAccount=null)
    {
        var file=new FileInfo(path);if(!file.Exists||file.Length>2*1024*1024)throw new InvalidDataException("群元数据缓存不存在或超过限额。");
        using var document=JsonDocument.Parse(File.ReadAllText(path));var root=document.RootElement;
        if(expectedAccount!=null&&(!root.TryGetProperty("AccountWorkspace",out var account)||account.ValueKind!=JsonValueKind.String||AccountKey.Parse(account.GetString()??"")!=expectedAccount))throw new InvalidDataException("诊断缓存缺少当前账号归属，不能套用其他账号或旧轮次缓存。");
        using var client=Process.GetProcessById(root.GetProperty("ClientPid").GetInt32());
        if(client.ProcessName!="Weixin"||client.StartTime.ToUniversalTime().Ticks!=root.GetProperty("ClientStartTicks").GetInt64())throw new InvalidDataException("群元数据属于其他客户端会话，不能自动导入。");
        var image=client.Modules.Cast<ProcessModule>().Single(x=>x.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase));
        using(var stream=File.Open(image.FileName,FileMode.Open,FileAccess.Read,FileShare.Read))if(Convert.ToHexString(SHA256.HashData(stream))!=ClientProfile.DllSha256)throw new InvalidDataException("客户端指纹已变更。");
        var rows=root.GetProperty("Groups").EnumerateArray().Select(x=>new GroupDirectoryEntry(x.GetProperty("RoomId").GetString()??"",x.GetProperty("Name").GetString()??"","LoginSessionIds")).ToArray();
        if(rows.Length>512)throw new InvalidDataException("群元数据超过限额。");
        foreach(var row in rows)MonitorTarget.Validate(new(ConversationKind.Group,row.RoomId,row.Name,Source:row.Source));
        return rows;
    }
}
