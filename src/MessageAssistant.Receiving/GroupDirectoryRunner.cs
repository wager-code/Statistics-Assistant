using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using MessageAssistant.Core;

namespace MessageAssistant.Receiving;
public sealed record GroupDirectoryEntry(string RoomId,string Name,string Source="ClientContactObservation") : DirectoryGroup(RoomId,Name,Source);
public sealed record GroupDirectoryReport(bool Started,int ExitCode,ulong Calls,ulong Groups,ulong Invalid,ulong Dropped,bool Truncated,bool EntryRestored,bool Drained)
{
    public bool CompleteListVerified=>false;
    public bool MessageBodiesRead=>false;
    public bool FromCache {get;init;}
    public void EnsureEnumerationCompleted(bool completed,bool queryExecuted)
    {
        if(Started&&completed&&!queryExecuted&&ExitCode==4&&EntryRestored&&Drained&&Groups==0&&Invalid==0&&Dropped==0&&!Truncated&&!FromCache)throw new GroupDirectoryIdleException();
        if(!completed||!queryExecuted||Groups>512)throw new InvalidOperationException("本轮群枚举未取得查询完成确认，不应用结果。");
    }
}
public sealed class GroupDirectoryIdleException() : InvalidOperationException("微信暂未触发联系人读取，当前显示已保存的群信息。") { }
public static class GroupDirectoryRunner
{
    public static string[] ValidateKnownGroups(IEnumerable<string> groups)
    {
        var ids=groups.ToArray();
        if(ids.Length is 0 or >512||ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length)throw new ArgumentException("群名查询需要1–512个不重复的已发现群ID。");
        foreach(var id in ids)MonitorTarget.Validate(new(ConversationKind.Group,id,""));
        return ids;
    }
    public static async Task<GroupNamesReport> ReadKnownNamesAsync(string directory,int pid,IEnumerable<string> groups,CancellationToken cancellationToken)
    {
        var ids=ValidateKnownGroups(groups);var scope=ids.ToHashSet(StringComparer.Ordinal);
        using var exe=Verify(Path.Combine(directory,"NativeTargetPreview.exe"),PreviewHostManifest.ExeSha256);
        using var dll=Verify(Path.Combine(directory,"NativeGroupNamePipeline.dll"),GroupPipelineManifest.DllSha256);
        var start=new ProcessStartInfo(Path.Combine(directory,"NativeTargetPreview.exe")){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=directory,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in new[]{"--read-known-group-names",pid.ToString(),"--agree-known-group-names"})start.ArgumentList.Add(arg);
        using var process=new Process{StartInfo=start};bool launched=false,executed=false,restored=false,drained=false,completed=false;ulong steps=0;var names=new Dictionary<string,string>(StringComparer.Ordinal);
        try{
            if(!process.Start())throw new InvalidOperationException("群名读取程序未能启动。");launched=true;var stderr=process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(ids));await process.StandardInput.FlushAsync();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);timeout.CancelAfter(TimeSpan.FromSeconds(110));
            while(await process.StandardOutput.ReadLineAsync(timeout.Token) is {} line){
                if(line.Length>8192)throw new InvalidDataException("群名数据帧超出限额。");
                using var document=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=8});var root=document.RootElement;string? kind=root.GetProperty("Kind").GetString();var value=root.GetProperty("Value");
                if(kind=="GroupStarted")continue;
                if(kind=="Group"){
                    string id=value.GetProperty("RoomId").GetString()??"",name=value.GetProperty("Name").GetString()??"";
                    if(!scope.Contains(id))throw new InvalidDataException("群名结果超出已发现群ID范围。");MonitorTarget.Validate(new(ConversationKind.Group,id,name));
                    if(string.IsNullOrWhiteSpace(name))continue;
                    if(names.TryGetValue(id,out string? prior)&&prior!=name)throw new InvalidDataException("同一群ID返回冲突名称。");names[id]=name;
                }else if(kind=="GroupCompleted"){
                    if(value.GetProperty("KnownGroups").GetInt32()!=ids.Length)throw new InvalidDataException("群名查询范围发生改变。");
                    executed=value.GetProperty("QueryExecuted").GetBoolean();restored=value.GetProperty("EntryRestored").GetBoolean();drained=value.GetProperty("Drained").GetBoolean();steps=value.GetProperty("Calls").GetUInt64();completed=true;
                    if(value.GetProperty("QueryError").GetUInt32()!=0)throw new InvalidOperationException("群名只读查询未完成，错误码 "+value.GetProperty("QueryError").GetUInt32()+"。");
                }else if(kind=="GroupFailed")throw new InvalidOperationException("群名读取被拦截（"+value.GetProperty("Reason").GetString()+"）。");
                else throw new InvalidDataException("未知群名数据帧。");
            }
            await process.WaitForExitAsync(timeout.Token);await stderr;
            if(!executed)throw new InvalidOperationException("本轮没有观察到联系人读取线程活动，尚未取得群名。");
            if(process.ExitCode!=0||!completed||!restored||!drained)throw new InvalidOperationException("群名组件恢复未确认，不应用本轮结果。");
            return new(true,ids.Length,names,steps,restored,drained);
        }finally{if(launched&&!process.HasExited){try{await process.StandardInput.WriteLineAsync("stop");await process.StandardInput.FlushAsync();await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch(Exception ex)when(ex is TimeoutException or IOException){if(!process.HasExited)process.Kill();await process.WaitForExitAsync();}}}
    }
    public static async Task<GroupDirectoryReport> RunAsync(string directory,int pid,Action<GroupDirectoryEntry> group,Action<string> status,CancellationToken cancellationToken,bool recentSessions=true,bool enumerateGroups=false)
    {
        using var exe=Verify(Path.Combine(directory,"NativeTargetPreview.exe"),PreviewHostManifest.ExeSha256);
        using var dll=Verify(Path.Combine(directory,enumerateGroups?"NativeGroupNamePipeline.dll":recentSessions?"NativeGroupSessionDiscovery.dll":"NativeGroupDiscoveryUi.dll"),enumerateGroups?GroupPipelineManifest.DllSha256:recentSessions?GroupDiscoveryManifest.SessionDllSha256:GroupDiscoveryManifest.UiDllSha256);
        var start=new ProcessStartInfo(Path.Combine(directory,"NativeTargetPreview.exe")){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=directory,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in new[]{enumerateGroups?"--enumerate-contact-groups-prepare":recentSessions?"--discover-session-ids":"--discover-groups-ui",pid.ToString(),enumerateGroups?"--agree-group-id-name-enumeration":"--agree-group-metadata-only"})start.ArgumentList.Add(arg);
        using var process=new Process{StartInfo=start};bool launched=false,started=false,restored=false,drained=false,truncated=false,fromCache=false,queryExecuted=false,completed=false;ulong calls=0,groups=0,invalid=0,dropped=0;
        try{
            if(!process.Start())throw new InvalidOperationException("群目录验证程序未能启动。");launched=true;var stderr=process.StandardError.ReadToEndAsync();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);timeout.CancelAfter(TimeSpan.FromSeconds(110));
            while(await process.StandardOutput.ReadLineAsync(timeout.Token) is {} line){if(line.Length>8192)throw new InvalidDataException("群目录帧超出限额。");
                using var document=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=8});var root=document.RootElement;string? kind=root.GetProperty("Kind").GetString();var value=root.GetProperty("Value");
                if(kind=="GroupCacheLoaded"){if(recentSessions||enumerateGroups)throw new InvalidDataException("当前群目录刷新拒绝复用旧轮次缓存。");started=true;fromCache=true;status("已读取通讯录观察缓存；不能据此确认当前登录账号的完整群列表。");}
                else if(kind=="GroupStarted"){started=true;status(enumerateGroups?"正在等待微信联系人线程，只读获取群ID和群名（最多512个群）。":recentSessions?"已开始90秒最近会话群ID观察；不读取正文，群名可能待补全。":"已开始90秒通讯录群元数据观察；不读取消息正文，完整名单尚未确认。");}
                else if(kind=="Group"){string id=value.GetProperty("RoomId").GetString()??"",name=value.GetProperty("Name").GetString()??"";MonitorTarget.Validate(new(ConversationKind.Group,id,name));group(new(id,name,enumerateGroups?"ContactGroupEnumeration":recentSessions?"LoginSessionIds":"ClientContactObservation"));}
                else if(kind=="GroupCompleted"){completed=true;if(enumerateGroups){queryExecuted=value.GetProperty("QueryExecuted").GetBoolean();if(value.GetProperty("QueryError").GetUInt32()!=0)throw new InvalidOperationException("群目录只读查询失败，不应用结果。");}calls=value.GetProperty("Calls").GetUInt64();groups=value.GetProperty("Groups").GetUInt64();invalid=value.GetProperty("Invalid").GetUInt64();dropped=value.GetProperty("Dropped").GetUInt64();truncated=value.GetProperty("Truncated").GetBoolean();restored=value.GetProperty("EntryRestored").GetBoolean();drained=value.GetProperty("Drained").GetBoolean();}
                else if(kind=="GroupFailed")throw new InvalidOperationException("群目录验证被拦截（"+value.GetProperty("Reason").GetString()+"）。");
                else throw new InvalidDataException("未知群目录帧。");
            }
            await process.WaitForExitAsync(timeout.Token);await stderr;
            var report=new GroupDirectoryReport(started,process.ExitCode,calls,groups,invalid,dropped,truncated,restored,drained){FromCache=fromCache};
            if(enumerateGroups)report.EnsureEnumerationCompleted(completed,queryExecuted);return report;
        }finally{if(launched&&!process.HasExited){try{await process.StandardInput.WriteLineAsync("stop");await process.StandardInput.FlushAsync();await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch(Exception ex)when(ex is TimeoutException or IOException){if(!process.HasExited)process.Kill();await process.WaitForExitAsync();}}}
    }
    private static FileStream Verify(string path,string expected){if(expected.Length!=64||!File.Exists(path))throw new InvalidOperationException("缺少已校验的群目录组件，请使用完整新版目录。");var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);try{if(Convert.ToHexString(SHA256.HashData(stream))!=expected)throw new InvalidDataException("群目录组件指纹不符。");return stream;}catch{stream.Dispose();throw;}}
}
public sealed record GroupNamesReport(bool QueryExecuted,int KnownGroups,IReadOnlyDictionary<string,string> Names,ulong SqliteSteps,bool EntryRestored,bool Drained)
{
    public bool CoversKnownGroups=>QueryExecuted&&Names.Count==KnownGroups;
    public bool CompleteWeChatDirectoryVerified=>false;
}
