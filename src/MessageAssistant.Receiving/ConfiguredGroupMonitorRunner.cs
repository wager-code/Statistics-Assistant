using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;

namespace MessageAssistant.Receiving;
public sealed class ConfiguredGroupControl
{
    private readonly Channel<GroupMonitorSelection> changes=Channel.CreateBounded<GroupMonitorSelection>(new BoundedChannelOptions(1){FullMode=BoundedChannelFullMode.DropOldest,SingleReader=true});
    private readonly TaskCompletionSource stopped=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal ChannelReader<GroupMonitorSelection> Changes=>changes.Reader;
    internal Task Stopped=>stopped.Task;
    public void Update(GroupMonitorSelection selection){selection.Validate();changes.Writer.TryWrite(selection);}
    public void Stop()=>stopped.TrySetResult();
}
public sealed record GroupMonitorNotice(string Stage,uint Revision=0,int Groups=0,string? Reason=null);
public static class ConfiguredGroupMonitorRunner
{
    public static async Task RunAsync(string directory,int pid,GroupMonitorPlan plan,ConfiguredGroupControl control,
        Func<IdentityPreviewFrame,Task> receive,Action<GroupMonitorNotice> notice,CancellationToken token)
    {
        var initial=plan.Current;initial.Validate();
        if(initial.Groups.Any(x=>x.Kind==MessageAssistant.Core.ConversationKind.Direct)&&!ConversationReceptionProfile.PrivateRuntimeValidated)throw new InvalidOperationException("私聊接收尚未通过本机身份、方向和正文核对，生产适配保持关闭。");
        if(initial.Groups.Length==0||!initial.CaptureBodies)throw new InvalidOperationException("请先开启至少一个群监控。");
        using var checkedExe=Verify(Path.Combine(directory,"NativeIdentityProbe.exe"),ConfiguredMonitorManifest.ExeSha256);
        using var checkedDll=Verify(Path.Combine(directory,"NativeGroupReceiverV08.dll"),ConfiguredMonitorManifest.DllSha256);
        using var process=new Process{StartInfo=new ProcessStartInfo(Path.Combine(directory,"NativeIdentityProbe.exe")){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=directory,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true}};
        foreach(string arg in new[]{"--pid",pid.ToString(),"--monitor-configured-groups"})process.StartInfo.ArgumentList.Add(arg);
        using var writerStop=CancellationTokenSource.CreateLinkedTokenSource(token);
        bool launched=false,completed=false,started=false;Task? writer=null;ulong last=0;
        try{
            token.ThrowIfCancellationRequested();if(!process.Start())throw new InvalidOperationException("群接收进程无法启动。");launched=true;
            var errors=DiscardErrors(process.StandardError);
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(initial));await process.StandardInput.FlushAsync();
            writer=Task.Run(async()=>{try{while(!writerStop.IsCancellationRequested){var change=control.Changes.WaitToReadAsync(writerStop.Token).AsTask();var ended=await Task.WhenAny(change,control.Stopped);if(ended==control.Stopped){await process.StandardInput.WriteLineAsync("stop");await process.StandardInput.FlushAsync();break;}if(!await change)break;while(control.Changes.TryRead(out var selection)){await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(selection));await process.StandardInput.FlushAsync();}}}catch(Exception ex)when(ex is OperationCanceledException or IOException or InvalidOperationException){}},writerStop.Token);
            while(await process.StandardOutput.ReadLineAsync(token) is{} line){
                if(line.Length>32768)throw new InvalidDataException("群接收帧超过限额。");
                using var document=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=8});var root=document.RootElement;var value=root.GetProperty("Value");string stage=root.GetProperty("Stage").GetString()??"";
                switch(stage){
                    case "KnownStoppedProbeVerified":notice(new(stage));break;
                    case "GroupMonitorStarted":
                        if(started||value.GetProperty("Session").GetGuid()!=initial.Session||!value.GetProperty("BodyCaptureEnabled").GetBoolean()||value.GetProperty("DatabaseWritesEnabled").GetBoolean()||value.GetProperty("MoneyEnabled").GetBoolean())throw new InvalidDataException("群接收会话范围不一致。");
                        started=true;notice(new(stage,value.GetProperty("Revision").GetUInt32(),value.GetProperty("Groups").GetInt32()));break;
                    case "GroupMonitorUpdated":notice(new(stage,value.GetProperty("Revision").GetUInt32(),value.GetProperty("Groups").GetInt32()));break;
                    case "GroupMonitorDiscarded":Advance(value.GetProperty("Sequence").GetUInt64());break;
                    case "GroupReceipt":
                        if(!started)throw new InvalidDataException("群接收尚未启动。");
                        var frame=value.Deserialize<IdentityPreviewFrame>()??throw new InvalidDataException("群接收帧无效。");Advance(frame.Sequence);
                        var decision=plan.Inspect(frame,DateTimeOffset.Now);
                        if(decision is IdentityDecision.NotSelected or IdentityDecision.StaleGrant or IdentityDecision.WrongSession)break;
                        if(decision!=IdentityDecision.Candidate||string.IsNullOrEmpty(frame.RawText)||frame.RawText.Contains('\0')||System.Text.Encoding.UTF8.GetByteCount(frame.RawText)>4095)throw new InvalidDataException("群消息身份、起点或正文校验失败。");
                        await receive(frame);break;
                    case "GroupMonitorCompleted":
                        completed=value.GetProperty("EntryRestored").GetBoolean()&&value.GetProperty("Drained").GetBoolean()&&value.GetProperty("Consumed").GetUInt64()==last&&value.GetProperty("Published").GetUInt64()==last&&value.GetProperty("Dropped").GetUInt64()==0&&value.GetProperty("Invalid").GetUInt64()==0&&value.GetProperty("MissingIdentity").GetUInt64()==0;
                        notice(new(stage,Reason:completed?null:"接收缺口或恢复结果异常"));break;
                    case "Failed":throw new InvalidOperationException("群接收已停止："+(value.GetProperty("Reason").GetString()??"Unknown"));
                    default:throw new InvalidDataException("未知的群接收控制帧。");
                }
            }
            await process.WaitForExitAsync(token);await errors;
            if(!completed||process.ExitCode!=0)throw new InvalidOperationException("群接收结束时未取得完整恢复确认，请核查后重试。");
        }finally{
            plan.Close();
            if(launched&&!process.HasExited){control.Stop();try{process.StandardInput.Close();}catch(IOException){}var drain=DiscardErrors(process.StandardOutput);try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}catch(TimeoutException){if(!process.HasExited)process.Kill();await process.WaitForExitAsync();}try{await drain;}catch(Exception ex)when(ex is IOException or InvalidOperationException){}}
            writerStop.Cancel();if(writer!=null){try{await writer;}catch(OperationCanceledException){}}
        }
        void Advance(ulong sequence){if(sequence!=last+1)throw new InvalidDataException("群接收序号存在缺口，已停止。");last=sequence;}
    }
    private static async Task DiscardErrors(StreamReader reader){while(await reader.ReadLineAsync() is not null){}}
    private static FileStream Verify(string path,string expected){if(expected.Length!=64||!File.Exists(path))throw new InvalidOperationException("群接收组件缺失，请使用完整发布包。");var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);try{if(Convert.ToHexString(SHA256.HashData(file))!=expected)throw new InvalidDataException("群接收组件指纹不一致。");return file;}catch{file.Dispose();throw;}}
}
