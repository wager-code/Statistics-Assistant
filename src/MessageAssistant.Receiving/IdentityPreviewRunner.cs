using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace MessageAssistant.Receiving;

public sealed record IdentityPreviewSummary(ulong Calls,ulong Published,ulong Consumed,int Unique,int Duplicates,
    ulong HistoricalSkipped,ulong MissingIdentity,ulong Invalid,ulong Dropped,bool Restored,bool Drained,int ExitCode);
public sealed record IdentityPreviewUpdate(string Stage,string Status,IdentityPreviewSession? Session=null,IdentityPreviewSummary? Summary=null);
public sealed class IdentityPreviewControl
{
    private readonly TaskCompletionSource stop=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task Stopping=>stop.Task;
    public void Stop()=>stop.TrySetResult();
}
public static class IdentityPreviewRunner
{
    public static async Task RunAsync(string directory,int pid,bool consent,IdentityPreviewControl control,
        Action<IdentityPreviewUpdate> update,CancellationToken token)
    {
        if(!consent)throw new InvalidOperationException("请先确认测试群并授权本轮正文核对。");
        using var executable=Verify(Path.Combine(directory,"NativeIdentityProbe.exe"),IdentityPreviewManifest.ExeSha256);
        using var library=Verify(Path.Combine(directory,"NativeGroupReceiverV08.dll"),IdentityPreviewManifest.DllSha256);
        using var process=new Process{StartInfo=new ProcessStartInfo(Path.Combine(directory,"NativeIdentityProbe.exe")){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=directory,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true}};
        foreach(var arg in new[]{"--pid",pid.ToString(),"--preview-test-group","--seconds","300"})process.StartInfo.ArgumentList.Add(arg);
        IdentityPreviewSession? session=null;bool launched=false;Task? stopper=null;
        using var stopTaskCancellation=new CancellationTokenSource();
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token);lifetime.CancelAfter(TimeSpan.FromSeconds(330));
        IdentityPreviewSummary? summary=null;
        try{
            if(!process.Start())throw new InvalidOperationException("验收组件启动失败。");launched=true;
            // Drain without retaining stderr; no real text is ever written to diagnostic files.
            var stderr=DrainErrors(process.StandardError);
            stopper=Task.Run(async()=>{try{await control.Stopping.WaitAsync(stopTaskCancellation.Token);await process.StandardInput.WriteLineAsync("stop");await process.StandardInput.FlushAsync();}catch(Exception ex)when(ex is OperationCanceledException or IOException or InvalidOperationException){} });
            while(await process.StandardOutput.ReadLineAsync(lifetime.Token) is{} line){
                if(line.Length>32768)throw new InvalidDataException("验收帧超过限额。");
                using var document=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=8});var root=document.RootElement;
                string stage=root.GetProperty("Stage").GetString()??"";var value=root.GetProperty("Value");
                switch(stage){
                    case "KnownStoppedProbeVerified":update(new(stage,"上轮组件已停止，指纹及入口恢复检查通过。"));break;
                    case "IdentityWindowStarted":
                        if(session!=null||value.GetProperty("RoomId").GetString()!=TargetPreviewProfile.RoomId||!value.GetProperty("BodyCaptureEnabled").GetBoolean()||value.GetProperty("DatabaseWritesEnabled").GetBoolean()||value.GetProperty("MoneyEnabled").GetBoolean())throw new InvalidDataException("验收范围不一致。");
                        session=new(value.GetProperty("Session").GetGuid(),TargetPreviewProfile.RoomId,value.GetProperty("Since").GetDateTimeOffset().ToUnixTimeSeconds());
                        update(new(stage,"5分钟正文与ID核对已开始。只接收此测试群的新文字，保存在本页内存。",session));break;
                    case "IdentityReceipt":
                        if(session is null)throw new InvalidDataException("正文先于启动确认。");
                        var frame=value.Deserialize<IdentityPreviewFrame>()??throw new InvalidDataException("验收正文帧无效。");
                        var result=session.Accept(frame,DateTimeOffset.Now);
                        if(result is not (IdentityDecision.Candidate or IdentityDecision.Duplicate))throw new InvalidDataException("正文身份、时间或授权校验未通过，已停止本轮验收。");
                        update(new(stage,$"有效消息 {session.Snapshot().Length} 条；重复投递 {session.Duplicates} 次。",session));break;
                    case "IdentityCompleted":
                        if(session is null||value.GetProperty("DatabaseWritten").GetBoolean()||value.GetProperty("MoneyEnabled").GetBoolean())throw new InvalidDataException("验收结束状态无效。");
                        summary=new(value.GetProperty("Calls").GetUInt64(),value.GetProperty("Published").GetUInt64(),value.GetProperty("Consumed").GetUInt64(),session.Snapshot().Length,session.Duplicates,
                            value.GetProperty("HistoricalSkipped").GetUInt64(),value.GetProperty("MissingIdentity").GetUInt64(),value.GetProperty("Invalid").GetUInt64(),value.GetProperty("Dropped").GetUInt64(),value.GetProperty("EntryRestored").GetBoolean(),value.GetProperty("Drained").GetBoolean(),-1);break;
                    case "Failed":throw new InvalidOperationException("原生验收未能完成："+(value.GetProperty("Reason").GetString()??"Unknown"));
                    default:throw new InvalidDataException("未知验收控制帧。");
                }
            }
            await process.WaitForExitAsync(lifetime.Token);await stderr;session?.Stop();
            if(summary is null)throw new InvalidOperationException("未收到恢复结果；请保留现场核查。");
            summary=summary with{ExitCode=process.ExitCode};
            bool ok=summary.ExitCode==0&&summary.Restored&&summary.Drained&&summary.Published==summary.Consumed&&summary.Invalid==0&&summary.Dropped==0&&summary.MissingIdentity==0;
            update(new("Completed",ok?$"本轮结束：唯一消息 {summary.Unique}，重复 {summary.Duplicates}，历史排除 {summary.HistoricalSkipped}；入口已恢复。请对照发送数量核对正文。":"本轮存在缺口、身份错误或恢复未确认，不能作为接收通过。",session,summary));
        }finally{
            session?.Stop();
            if(launched&&!process.HasExited){control.Stop();try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}catch(TimeoutException){if(!process.HasExited)process.Kill();await process.WaitForExitAsync();}}
            stopTaskCancellation.Cancel();if(stopper!=null)await stopper;
        }
    }
    private static async Task DrainErrors(StreamReader reader){while(await reader.ReadLineAsync() is not null){}}
    private static FileStream Verify(string path,string hash){
        if(hash.Length!=64||!File.Exists(path))throw new InvalidOperationException("缺少完整的群接收验收组件。");
        var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);try{if(Convert.ToHexString(SHA256.HashData(file))!=hash)throw new InvalidDataException("群接收验收组件指纹不一致。");return file;}catch{file.Dispose();throw;}
    }
}
