using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;

namespace MessageAssistant.Receiving;

public sealed record PreviewNotice(string Kind,string Description);
public sealed record PreviewReport(bool Started,int ExitCode,ulong Calls,ulong BodyReadAttempts,ulong Published,ulong Invalid,ulong Dropped,bool EntryRestored,bool Drained)
{
    public bool AutomaticAccountingEnabled=>false;
}
public sealed class PreviewControl
{
    private readonly Channel<string> commands=Channel.CreateUnbounded<string>();
    internal ChannelReader<string> Reader=>commands.Reader;
    public void Pause()=>commands.Writer.TryWrite("pause");
    public void Resume(long epoch) {if(epoch is <=0 or >uint.MaxValue)throw new ArgumentOutOfRangeException(nameof(epoch));commands.Writer.TryWrite("resume:"+epoch);}
    public void Stop()=>commands.Writer.TryWrite("stop");
}
public static class NativePreviewRunner
{
    public static async Task<PreviewReport> RunAsync(string directory,int pid,ReceiveSession session,Func<ReceiveLease?> current,
        PreviewControl control,Action<PreviewNotice> notice,CancellationToken cancellationToken)
    {
        var initial=current();
        if(initial is null||initial.Origin!=ReceiptOrigin.NativeResearch||initial.RoomId!=TargetPreviewProfile.RoomId||!session.IsCurrent(initial)||initial.Epoch>uint.MaxValue)
            throw new InvalidOperationException("请明确授权本次精确测试群实验。");
        using var checkedExe=Verify(Path.Combine(directory,"NativeTargetPreview.exe"),PreviewHostManifest.ExeSha256);
        using var checkedDll=Verify(Path.Combine(directory,"NativeGroupReceiver.dll"),NativeLabManifest.DllSha256);
        var start=new ProcessStartInfo(Path.Combine(directory,"NativeTargetPreview.exe")){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=directory,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in new[]{"--pid",pid.ToString(),"--room",initial.RoomId,"--epoch",initial.Epoch.ToString(),"--agree-target-text"})start.ArgumentList.Add(arg);
        using var process=new Process{StartInfo=start};bool launched=false;Task? writer=null;
        using var writerStop=new CancellationTokenSource();
        bool started=false,restored=false,drained=false;ulong calls=0,body=0,published=0,invalid=0,dropped=0;
        try {
            if(!process.Start())throw new InvalidOperationException("正文预览子进程启动失败。");launched=true;
            // Stderr is drained and discarded. Real bodies are never put in debug logs or exception text.
            var stderr=process.StandardError.ReadToEndAsync();
            writer=Task.Run(async()=>{await foreach(string command in control.Reader.ReadAllAsync(writerStop.Token)){
                await process.StandardInput.WriteLineAsync(command);await process.StandardInput.FlushAsync();}},writerStop.Token);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);timeout.CancelAfter(TimeSpan.FromSeconds(110));
            while(await process.StandardOutput.ReadLineAsync(timeout.Token) is { } line) {
                if(line.Length>8192)throw new InvalidDataException("接收帧超出限额。");
                using var document=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=8});
                var root=document.RootElement;string kind=root.GetProperty("Kind").GetString()??"";var value=root.GetProperty("Value");
                if(kind=="Receipt") {
                    var result=PreviewFrameGate.Accept(value,session,current());
                    if(result.Decision is ReceiptDecision.IdentityConflict or ReceiptDecision.CapacityReached or ReceiptDecision.Invalid or ReceiptDecision.WrongRoom)
                        throw new InvalidDataException("接收身份、容量或文本校验失败，已停止本次实验。");
                    notice(new("Receipt","已更新目标群内存暂存。"));
                } else if(kind=="Started") {
                    if(value.GetProperty("RoomId").GetString()!=initial.RoomId||value.GetProperty("Epoch").GetUInt32()!=initial.Epoch)throw new InvalidDataException("启动目标不一致。");
                    started=true;notice(new(kind,"90秒正文观察已开始，请从另一个账号向测试群发送消息。"));
                } else if(kind=="Summary") {
                    calls=value.GetProperty("Calls").GetUInt64();body=value.GetProperty("BodyReadAttempts").GetUInt64();published=value.GetProperty("Published").GetUInt64();
                    invalid=value.GetProperty("Invalid").GetUInt64();dropped=value.GetProperty("Dropped").GetUInt64();
                } else if(kind=="Stopped") {
                    restored=value.GetProperty("EntryBytesRestored").GetBoolean();drained=value.GetProperty("Drained").GetBoolean();notice(new(kind,"限时观察已结束，正在核对恢复结果。"));
                } else if(kind=="Failed") {
                    string reason=value.GetProperty("Reason").GetString()??"Unknown";
                    notice(new(kind,reason=="ReceiverAlreadyMapped_RestartClientFirst"?"当前微信仍映射上次探针，需要重启微信后再进行新一轮实验。":"预览实验被拦截或失败（"+reason+"）。"));
                } else if(kind is "Paused" or "Resumed")notice(new(kind,kind=="Paused"?"已暂停；暂停期间不会补采消息。":"已继续本次观察；旧批次仍被排除。"));
                else throw new InvalidDataException("不支持的接收控制帧。");
            }
            await process.WaitForExitAsync(timeout.Token);await stderr;
            return new(started,process.ExitCode,calls,body,published,invalid,dropped,restored,drained);
        }
        finally {
            if(launched&&!process.HasExited) {
                control.Stop();try {await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch(TimeoutException){if(!process.HasExited)process.Kill();await process.WaitForExitAsync();}
            }
            writerStop.Cancel();if(writer!=null){try{await writer;}catch(Exception ex)when(ex is OperationCanceledException or IOException or InvalidOperationException){}}
        }
    }
    private static FileStream Verify(string path,string expected)
    {
        if(expected.Length!=64||!File.Exists(path))throw new InvalidOperationException("缺少经过构建验证的正文实验组件，请使用完整发布目录。");
        var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try{if(Convert.ToHexString(SHA256.HashData(file))!=expected)throw new InvalidDataException("正文实验组件指纹不一致。");return file;}catch{file.Dispose();throw;}
    }
}
