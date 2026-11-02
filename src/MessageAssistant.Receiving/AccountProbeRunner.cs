using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

// Only an owned, fingerprint-checked helper touches the native snapshot API.
// Its private pipe contains opaque keys/cookies; never redirect it to a log.
public static class AccountProbeRunner
{
    public static async Task<WeChatAccountProbe.Snapshot> ReadAsync(string directory,WeChatProcess client,CancellationToken token)
    {
        string path=Path.Combine(directory,"NativeTargetPreview.exe");
        using var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(Convert.ToHexString(SHA256.HashData(file))!=PreviewHostManifest.ExeSha256)throw new InvalidDataException("账号观察子进程指纹不匹配。");
        var start=new ProcessStartInfo(path){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=directory,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in new[]{"--probe-account-identity",client.Pid.ToString(),client.Started.ToString(),"--agree-account-identity"})start.ArgumentList.Add(arg);
        using var process=new Process{StartInfo=start};bool launched=false;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try{
            if(!process.Start())throw new InvalidOperationException("账号观察子进程未能启动。");launched=true;
            var error=Discard(process.StandardError);
            string? line=await process.StandardOutput.ReadLineAsync(timeout.Token);
            if(line is null){await process.WaitForExitAsync(timeout.Token);await error;throw new InvalidOperationException("账号观察未取得数据，子进程退出码 "+process.ExitCode+"。");}
            if(line.Length>4096)throw new InvalidDataException("账号观察没有取得有效数据帧。");
            var sample=JsonSerializer.Deserialize<WeChatAccountProbe.Snapshot>(line)??throw new InvalidDataException("账号观察数据帧无效。");
            if(await process.StandardOutput.ReadLineAsync(timeout.Token)!=null)throw new InvalidDataException("账号观察返回额外数据帧。");
            await process.WaitForExitAsync(timeout.Token);await error;if(process.ExitCode!=0)throw new InvalidOperationException("账号观察子进程未正常结束，身份未确认。");
            if(sample.ContactDirectories<0||sample.ContactDirectories>65536||sample.ProfileCookie is{} cookie&&(cookie.Length!=64||cookie.Any(c=>!char.IsAsciiHexDigit(c)))||sample.IsCandidate&&(sample.ModuleBase<65536||sample.ModuleBase>0x7fffffffffff))throw new InvalidDataException("账号观察返回无效范围。");
            return sample;
        }finally{if(launched&&!process.HasExited){process.Kill();await process.WaitForExitAsync();}}
    }
    private static async Task Discard(StreamReader stream){while(await stream.ReadLineAsync()!=null){}}
}
