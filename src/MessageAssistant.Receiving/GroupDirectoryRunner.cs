using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using MessageAssistant.Core;

namespace MessageAssistant.Receiving;
public sealed record GroupDirectoryEntry(string RoomId,string Name,string Source="ClientContactObservation");
public sealed record GroupDirectoryReport(bool Started,int ExitCode,ulong Calls,ulong Groups,ulong Invalid,ulong Dropped,bool Truncated,bool EntryRestored,bool Drained)
{
    public bool CompleteListVerified=>false;
    public bool MessageBodiesRead=>false;
}
public static class GroupDirectoryRunner
{
    public static async Task<GroupDirectoryReport> RunAsync(string directory,int pid,Action<GroupDirectoryEntry> group,Action<string> status,CancellationToken cancellationToken,bool recentSessions=true)
    {
        using var exe=Verify(Path.Combine(directory,"NativeTargetPreview.exe"),PreviewHostManifest.ExeSha256);
        using var dll=Verify(Path.Combine(directory,recentSessions?"NativeGroupSessionDiscovery.dll":"NativeGroupDiscoveryUi.dll"),recentSessions?GroupDiscoveryManifest.SessionDllSha256:GroupDiscoveryManifest.UiDllSha256);
        var start=new ProcessStartInfo(Path.Combine(directory,"NativeTargetPreview.exe")){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=directory,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in new[]{recentSessions?"--discover-session-ids":"--discover-groups-ui",pid.ToString(),"--agree-group-metadata-only"})start.ArgumentList.Add(arg);
        using var process=new Process{StartInfo=start};bool launched=false,started=false,restored=false,drained=false,truncated=false;ulong calls=0,groups=0,invalid=0,dropped=0;
        try{
            if(!process.Start())throw new InvalidOperationException("群目录验证程序未能启动。");launched=true;var stderr=process.StandardError.ReadToEndAsync();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);timeout.CancelAfter(TimeSpan.FromSeconds(110));
            while(await process.StandardOutput.ReadLineAsync(timeout.Token) is {} line){if(line.Length>8192)throw new InvalidDataException("群目录帧超出限额。");
                using var document=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=8});var root=document.RootElement;string? kind=root.GetProperty("Kind").GetString();var value=root.GetProperty("Value");
                if(kind=="GroupCacheLoaded"){started=true;status("已读取本次微信进程中保存的群目录缓存，无需再次加载；群名可能仍待补全。");}
                else if(kind=="GroupStarted"){started=true;status(recentSessions?"已开始90秒最近会话群ID观察；不读取正文，群名可能待补全。":"已开始90秒通讯录群元数据观察；不读取消息正文，完整名单尚未确认。");}
                else if(kind=="Group"){string id=value.GetProperty("RoomId").GetString()??"",name=value.GetProperty("Name").GetString()??"";MonitorTarget.Validate(new(ConversationKind.Group,id,name));group(new(id,name,recentSessions?"LoginSessionIds":"ClientContactObservation"));}
                else if(kind=="GroupCompleted"){calls=value.GetProperty("Calls").GetUInt64();groups=value.GetProperty("Groups").GetUInt64();invalid=value.GetProperty("Invalid").GetUInt64();dropped=value.GetProperty("Dropped").GetUInt64();truncated=value.GetProperty("Truncated").GetBoolean();restored=value.GetProperty("EntryRestored").GetBoolean();drained=value.GetProperty("Drained").GetBoolean();}
                else if(kind=="GroupFailed")throw new InvalidOperationException("群目录验证被拦截（"+value.GetProperty("Reason").GetString()+"）。");
                else throw new InvalidDataException("未知群目录帧。");
            }
            await process.WaitForExitAsync(timeout.Token);await stderr;return new(started,process.ExitCode,calls,groups,invalid,dropped,truncated,restored,drained);
        }finally{if(launched&&!process.HasExited){try{await process.StandardInput.WriteLineAsync("stop");await process.StandardInput.FlushAsync();await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch(Exception ex)when(ex is TimeoutException or IOException){if(!process.HasExited)process.Kill();await process.WaitForExitAsync();}}}
    }
    private static FileStream Verify(string path,string expected){if(expected.Length!=64||!File.Exists(path))throw new InvalidOperationException("缺少已校验的群目录组件，请使用完整新版目录。");var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);try{if(Convert.ToHexString(SHA256.HashData(stream))!=expected)throw new InvalidDataException("群目录组件指纹不符。");return stream;}catch{stream.Dispose();throw;}}
}
