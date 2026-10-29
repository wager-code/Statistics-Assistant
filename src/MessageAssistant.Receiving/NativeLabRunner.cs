using System.Diagnostics;
using System.Security.Cryptography;

namespace MessageAssistant.Receiving;

public static class NativeLabRunner
{
    public static async Task<byte[]> RunAsync(string applicationDirectory,string temporaryDirectory,CancellationToken cancellationToken=default)
    {
        var exe=Path.Combine(applicationDirectory,"NativeReceiverLab.exe");
        var dll=Path.Combine(applicationDirectory,"NativeGroupReceiver.dll");
        using var verifiedExe=Verify(exe,NativeLabManifest.ExeSha256);
        using var verifiedDll=Verify(dll,NativeLabManifest.DllSha256);
        Directory.CreateDirectory(temporaryDirectory);
        string fixture=Path.Combine(Path.GetFullPath(temporaryDirectory),"native-synthetic-"+Guid.NewGuid().ToString("N")+".snapshot");
        var start=new ProcessStartInfo(exe) { UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=applicationDirectory,
            RedirectStandardOutput=true,RedirectStandardError=true };
        start.ArgumentList.Add(dll);start.ArgumentList.Add(fixture);
        using var process=new Process { StartInfo=start };
        try {
            if(!process.Start()) throw new InvalidOperationException("原生实验启动失败。");
            var stdout=process.StandardOutput.ReadToEndAsync(cancellationToken);var stderr=process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch(OperationCanceledException) { if(!process.HasExited) process.Kill(); throw new InvalidOperationException("原生合成实验超时，已结束本次自建实验进程。"); }
            await Task.WhenAll(stdout,stderr);
            if(process.ExitCode!=0) throw new InvalidOperationException("原生自检未通过，请查看原生测试构建报告。");
            if(!File.Exists(fixture)||new FileInfo(fixture).Length!=NativeSnapshotReader.Size) throw new InvalidDataException("原生实验快照未完成。");
            return await File.ReadAllBytesAsync(fixture,cancellationToken);
        }
        finally { if(File.Exists(fixture)) File.Delete(fixture); }
    }
    private static FileStream Verify(string path,string expected)
    {
        if(expected.Length!=64 || !File.Exists(path)) throw new InvalidOperationException("缺少已完成构建验证的原生实验组件，请使用完整发布文件夹。");
        var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try { if(Convert.ToHexString(SHA256.HashData(file))!=expected) throw new InvalidDataException("原生组件指纹不符，已停止启动。"); return file; }
        catch { file.Dispose();throw; }
    }
}
