using System.Diagnostics;

namespace MessageAssistant.Receiving;

// Process identity is deliberately separate from login-account identity.
public sealed record WeChatProcess(int Pid,long Started);
public interface IWeChatProcessLocator
{
    Task<WeChatProcess?> FindAsync(CancellationToken token=default);
}
public sealed class WeChatProcessLocator : IWeChatProcessLocator
{
    public Task<WeChatProcess?> FindAsync(CancellationToken token=default)=>Task.Run(()=>{
        var clients=new List<WeChatProcess>();
        foreach(var process in Process.GetProcessesByName("Weixin"))using(process){
            token.ThrowIfCancellationRequested();
            if(process.Modules.Cast<ProcessModule>().Any(m=>m.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase)))clients.Add(new(process.Id,process.StartTime.ToUniversalTime().Ticks));
        }
        return clients.Count==1?clients[0]:null;
    },token);
}
public interface IGroupReceiverTransport
{
    Task RunAsync(int pid,GroupMonitorPlan plan,ConfiguredGroupControl control,Func<IdentityPreviewFrame,Task> receive,Action<GroupMonitorNotice> notice,CancellationToken token);
}
public sealed class NativeGroupReceiverTransport(string directory) : IGroupReceiverTransport
{
    public Task RunAsync(int pid,GroupMonitorPlan plan,ConfiguredGroupControl control,Func<IdentityPreviewFrame,Task> receive,Action<GroupMonitorNotice> notice,CancellationToken token)=>
        ConfiguredGroupMonitorRunner.RunAsync(directory,pid,plan,control,receive,notice,token);
}
public static class MonitoringError
{
    public static string Describe(Exception ex)=>ex is ArgumentException or InvalidOperationException or InvalidDataException?ex.Message:$"操作未完成（0x{ex.HResult:X8}）。";
}
