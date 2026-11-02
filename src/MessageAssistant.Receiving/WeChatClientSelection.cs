using System.Diagnostics;

namespace MessageAssistant.Receiving;

public sealed record WeChatClientInfo(WeChatProcess Process,string Version);
public interface IWeChatClientCatalog
{
    Task<IReadOnlyList<WeChatClientInfo>> ListAsync(CancellationToken token=default);
}
public interface IWeChatProcessSelection
{
    long Generation {get;}
    bool IsSelected(WeChatProcess process);
}
public sealed class WeChatClientCatalog : IWeChatClientCatalog
{
    public Task<IReadOnlyList<WeChatClientInfo>> ListAsync(CancellationToken token=default)=>Task.Run<IReadOnlyList<WeChatClientInfo>>(()=>{
        var rows=new List<WeChatClientInfo>();
        foreach(var process in Process.GetProcessesByName("Weixin"))using(process){
            token.ThrowIfCancellationRequested();
            try{
                var module=process.Modules.Cast<ProcessModule>().FirstOrDefault(x=>x.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase));
                if(module!=null)rows.Add(new(new(process.Id,process.StartTime.ToUniversalTime().Ticks),module.FileVersionInfo.FileVersion??"未知"));
            }catch(Exception ex)when(ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException){/* Exited/inaccessible process is never selected. */}
        }
        return rows.OrderBy(x=>x.Process.Started).ThenBy(x=>x.Process.Pid).ToArray();
    },token);
}

// A process choice is a routing hint only. Account/provider checks still own
// login identity. Explicit choices never fall back to another running client.
public sealed class WeChatClientSelection(IWeChatClientCatalog catalog) : IWeChatProcessLocator,IWeChatProcessSelection
{
    public IReadOnlyList<WeChatClientInfo> Clients {get;private set;}=[];
    public WeChatProcess? Selected {get;private set;}
    public long Generation {get;private set;}
    public bool HasExplicitChoice {get;private set;}
    public bool IsSelected(WeChatProcess process)=>Selected==process&&Clients.Any(x=>x.Process==process);
    public void RequireChoice(){Selected=null;HasExplicitChoice=true;Generation++;}
    public void RestoreHint(WeChatProcess process){if(process.Pid<=0||process.Started<=0)return;Selected=process;HasExplicitChoice=true;Generation++;}
    public void Select(WeChatProcess process){if(!Clients.Any(x=>x.Process==process))throw new InvalidOperationException("该微信已退出或列表已变化，请刷新后重新选择。");if(Selected==process&&HasExplicitChoice)return;Selected=process;HasExplicitChoice=true;Generation++;}
    public async Task<IReadOnlyList<WeChatClientInfo>> RefreshAsync(CancellationToken token=default)
    {
        try{Clients=(await catalog.ListAsync(token)).ToArray();}
        catch{Clients=[];throw;}
        if(!HasExplicitChoice){var next=Clients.Count==1?Clients[0].Process:null;if(next!=Selected){Selected=next;Generation++;}}
        return Clients;
    }
    public async Task<WeChatProcess?> FindAsync(CancellationToken token=default){await RefreshAsync(token);return Selected is{} process&&IsSelected(process)?process:null;}
}
