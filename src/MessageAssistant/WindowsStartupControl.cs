using MessageAssistant.Core;
using Microsoft.Win32;
using Windows.ApplicationModel;
namespace MessageAssistant;
internal sealed class WindowsStartupControl:IStartupControl
{
    private const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run",ValueName="WeChatMessageAssistant";
    private readonly string command=StartupCommand.Build(Environment.ProcessPath??throw new InvalidOperationException("找不到应用程序路径。"),Environment.GetCommandLineArgs().Contains("--portable"));
    private static bool Packaged{get{try{return Package.Current.Id.FullName.Length>0;}catch(Exception ex) when(ex is InvalidOperationException||ex.HResult==unchecked((int)0x80073D54)){return false;}}}
    private static StartupState State(StartupTaskState state)=>new(state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy,state switch{StartupTaskState.DisabledByUser=>"Windows已由用户禁用，请在系统启动应用设置中手动更改。",StartupTaskState.DisabledByPolicy=>"Windows策略禁止开机启动。",StartupTaskState.EnabledByPolicy=>"Windows策略已启用开机启动。",StartupTaskState.Enabled=>"开机启动已开启。",_=>"开机启动已关闭。"});
    public async Task<StartupState> ReadAsync(){if(Packaged)return State((await StartupTask.GetAsync(ValueName)).State);using var key=Registry.CurrentUser.OpenSubKey(RunPath);string? saved=key?.GetValue(ValueName) as string;return new(saved==command,saved is null?"开机启动已关闭。":saved==command?"已配置当前程序登录启动，是否执行以Windows启动应用设置为准。":"另一位置的助手已配置启动；保存开启将改为当前程序。");}
    public async Task<StartupState> SetAsync(bool enabled){if(Packaged){var task=await StartupTask.GetAsync(ValueName);if(enabled)return State(await task.RequestEnableAsync());task.Disable();return State(task.State);}using(var key=Registry.CurrentUser.CreateSubKey(RunPath)){if(enabled)key.SetValue(ValueName,command,RegistryValueKind.String);else key.DeleteValue(ValueName,false);}return await ReadAsync();}
}
