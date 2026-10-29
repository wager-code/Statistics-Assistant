using System.Diagnostics;
using MessageAssistant.Core;
using MessageAssistant.Storage;
using MessageAssistant.Receiving;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MessageAssistant;
public sealed partial class MonitorWorkspace:UserControl
{
 private MessageStore? store;private MonitorTarget? selected;private bool refreshing;private CancellationTokenSource? discovery;
 private readonly AutomaticDirectoryPolicy automaticDirectory = new();
 private (int Pid,long Started)? observedClient;
 internal Func<int,bool,Action<GroupDirectoryEntry>,Action<string>,CancellationToken,Task<GroupDirectoryReport>> DirectoryReader {get;set;} =
  (pid,recent,row,status,token)=>GroupDirectoryRunner.RunAsync(AppContext.BaseDirectory,pid,row,status,token,recent);
 public event Action? ConfigurationChanged;
 public event Action? DiagnosticsRequested;
 private readonly HashSet<string> activeRooms=new(StringComparer.Ordinal);
 private sealed record TargetRow(MonitorTarget Target,string ReceptionStatus){public string Heading=>Target.Heading;public string Detail=>Target.TargetId;public bool IsEnabled=>Target.IsEnabled;}
 public void SetRuntimeState(string state,IEnumerable<string> rooms){var next=rooms.ToArray();bool changed=!activeRooms.SetEquals(next);activeRooms.Clear();foreach(var room in next)activeRooms.Add(room);RuntimeStatus.Text=state;if(changed)Refresh();}
 public MonitorWorkspace(){InitializeComponent();MonitorTabs.Items.Remove(PrivateTab);}
 public void Configure(MessageStore source){store=source;Refresh();}
 private void Refresh(){if(store is null)return;refreshing=true;try{var all=store.MonitorTargets();var groups=all.Where(x=>x.Kind==ConversationKind.Group).ToArray();GroupList.ItemsSource=groups.Select(x=>new TargetRow(x,activeRooms.Contains(x.TargetId)&&x.IsEnabled?"正在接收":x.IsEnabled?"等待连接":"已关闭")).ToArray();GroupEmpty.Visibility=groups.Length==0?Visibility.Visible:Visibility.Collapsed;DirectorySummary.Text=$"已保存{groups.Length}个群 · 已开启{groups.Count(x=>x.IsEnabled)}个 · 微信名称已取得{groups.Count(x=>!string.IsNullOrWhiteSpace(x.DisplayName))}个";PrivateList.ItemsSource=all.Where(x=>x.Kind==ConversationKind.Direct).Select(x=>new TargetRow(x,"私聊接收尚未启用")).ToArray();}finally{refreshing=false;}}
 private void RefreshClick(object sender,RoutedEventArgs e){try{Refresh();}catch(Exception ex){MonitorStatus.Text=Error(ex);}}
 private static string Error(Exception ex)=>ex is ArgumentException or InvalidOperationException or InvalidDataException?ex.Message:$"操作未完成（0x{ex.HResult:X8}）。";
 private void TargetToggled(object sender,RoutedEventArgs e)
 {
  if(refreshing||store is null||sender is not ToggleSwitch toggle||toggle.DataContext is not TargetRow row)return;var target=row.Target;
  if(toggle.IsOn==target.IsEnabled)return;
  try{selected=store.SaveMonitor(target with{Preference=toggle.IsOn?MonitorPreference.Enabled:MonitorPreference.Closed},target.Revision);Refresh();SelectedTarget.Text=selected.Detail;MonitorStatus.Text="群开关已保存，正在应用接收范围。";ConfigurationChanged?.Invoke();}catch(Exception ex){MonitorStatus.Text=Error(ex);Refresh();}
 }
 private void AddPrivateClick(object sender,RoutedEventArgs e)
 {
  if(store is null)return;try{selected=store.SaveMonitor(new(ConversationKind.Direct,PrivateId.Text.Trim(),PrivateName.Text.Trim()),null);Refresh();MonitorStatus.Text="私聊用户已添加，默认关闭；接收和用户身份仍需实际验证。";}catch(Exception ex){MonitorStatus.Text=Error(ex);}
 }
 private void SelectedTargetChanged(object sender,SelectionChangedEventArgs e){if(!refreshing&&((ListView)sender).SelectedItem is TargetRow row){selected=row.Target;SelectedTarget.Text=selected.Detail;AliasInput.Text=selected.LocalAlias??"";}}
 private void SaveAliasClick(object sender,RoutedEventArgs e){if(store is null||selected is null){MonitorStatus.Text="请先选择一个群或私聊用户。";return;}try{selected=store.SaveMonitor(selected with{LocalAlias=AliasInput.Text.Trim()},selected.Revision);Refresh();MonitorStatus.Text="本地备注已保存，自动刷新不会覆盖此备注。";}catch(Exception ex){MonitorStatus.Text=Error(ex);}}
 public int ImportCurrentSessionDirectory(string path)
 {
  if(store is null)throw new InvalidOperationException("数据库未打开。");
  var file=new FileInfo(path);if(!file.Exists||file.Length>2*1024*1024)throw new InvalidDataException("群元数据缓存不存在或超过限额。");
  using var document=System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));var root=document.RootElement;
  using var client=Process.GetProcessById(root.GetProperty("ClientPid").GetInt32());
  if(client.ProcessName!="Weixin"||client.StartTime.ToUniversalTime().Ticks!=root.GetProperty("ClientStartTicks").GetInt64())throw new InvalidDataException("群元数据属于其他客户端会话，不能自动导入。");
  var image=client.Modules.Cast<ProcessModule>().Single(x=>x.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase));
  using(var stream=File.Open(image.FileName,FileMode.Open,FileAccess.Read,FileShare.Read))if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream))!=ClientProfile.DllSha256)throw new InvalidDataException("客户端指纹已变更。");
  var rows=root.GetProperty("Groups").EnumerateArray().Select(x=>new MonitorTarget(ConversationKind.Group,x.GetProperty("RoomId").GetString()??"",x.GetProperty("Name").GetString()??"",Source:"LoginSessionIds")).ToArray();
  if(rows.Length>512)throw new InvalidDataException("群元数据超过限额。");foreach(var row in rows)MonitorTarget.Validate(row);
  foreach(var row in rows)store.ObserveGroup(row.TargetId,row.DisplayName,row.Source);Refresh();
  DirectoryStatus.Text=$"已载入本次会话观察到的 {rows.Length} 个群ID。新群默认关闭；群名及完整名单仍待补全。";return rows.Length;
 }
 private void ChangeSelectedClick(object sender,RoutedEventArgs e)
 {
  if(store is null||selected is null){MonitorStatus.Text="请先选择一个群或私聊用户。";return;}
  try{string? action=((Button)sender).Tag?.ToString();if(action=="delete"){store.DeleteMonitor(selected);selected=null;SelectedTarget.Text="配置已移除；消息记录未删除。";}
   else {selected=store.SaveMonitor(selected with{Preference=action=="pause"?MonitorPreference.Paused:MonitorPreference.Closed},selected.Revision);SelectedTarget.Text=selected.Detail;}
   Refresh();MonitorStatus.Text="群聊与私聊配置独立保存。";ConfigurationChanged?.Invoke();
  }catch(Exception ex){MonitorStatus.Text=Error(ex);Refresh();}
 }
 private async void DiscoverClick(object sender,RoutedEventArgs e)
 {
  await DiscoverManuallyAsync(true);
 }
 private async void DiscoverAdvancedClick(object sender,RoutedEventArgs e)=>await DiscoverManuallyAsync(DirectoryRange.SelectedIndex==0);
 private async Task DiscoverManuallyAsync(bool recent)
 {
  if(store is null||discovery is not null)return;
  try{int pid=await Task.Run(()=>{var found=new List<int>();foreach(var process in Process.GetProcessesByName("Weixin"))using(process)if(process.Modules.Cast<ProcessModule>().Any(x=>x.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase)))found.Add(process.Id);if(found.Count!=1)throw new InvalidOperationException("等待唯一微信主进程，登录后会自动尝试。");return found[0];});await ReadDirectoryAsync(pid,recent);}
  catch(Exception ex){DirectoryStatus.Text=Error(ex);}
 }
 public Task ObserveClientAsync(int pid,long started)
 {
  if(store is null)return Task.CompletedTask;
  if(observedClient is not null&&observedClient!=(pid,started))discovery?.Cancel();
  observedClient=(pid,started);
  return automaticDirectory.TryBegin(pid,started,discovery is not null)?ReadDirectoryAsync(pid,true):Task.CompletedTask;
 }
 private async Task ReadDirectoryAsync(int pid,bool recent)
 {
  if(store is null||discovery is not null)return;
  discovery=new();var current=discovery;DiscoverButton.IsEnabled=AdvancedDiscoverButton.IsEnabled=false;StopDirectoryButton.IsEnabled=true;DirectoryStatus.Text="正在读取微信可提供的群信息…";
  try{
   var result=await DirectoryReader(pid,recent,row=>{if(discovery==current&&!current.IsCancellationRequested){store.ObserveGroup(row.RoomId,row.Name,row.Source);Refresh();}},text=>{if(discovery==current)DirectoryTechnical.Text=text;},current.Token);
   if(current.IsCancellationRequested)return;
   DirectoryTechnical.Text=$"调用 {result.Calls}，群记录 {result.Groups}，无效 {result.Invalid}，丢弃 {result.Dropped}，入口恢复 {result.EntryRestored}，排空 {result.Drained}，退出码 {result.ExitCode}。";
   DirectoryStatus.Text=result.ExitCode!=0||!result.EntryRestored||!result.Drained?"群信息读取未正常结束，请查看高级诊断。":result.Groups==0?"本轮没有取得群信息；已保存的群配置仍可使用。":"已更新本轮可获取的群信息；完整名单和群名覆盖仍未确认。";
   if(result.Truncated)DirectoryStatus.Text+="本轮达到512群上限。";
  }catch(OperationCanceledException){DirectoryStatus.Text="本轮群信息读取已结束；已保存配置保留。";}
  catch(Exception ex){DirectoryTechnical.Text=Error(ex);DirectoryStatus.Text="群信息自动读取未完成，请查看高级诊断；已保存配置保留。";}
  finally{current.Dispose();if(discovery==current){discovery=null;DiscoverButton.IsEnabled=AdvancedDiscoverButton.IsEnabled=true;StopDirectoryButton.IsEnabled=false;}}
 }
 private void OpenDiagnosticsClick(object sender,RoutedEventArgs e)=>DiagnosticsRequested?.Invoke();
 private void OpenPrivateClick(object sender,RoutedEventArgs e)=>ShowPrivatePreview();
 private void StopDirectoryClick(object sender,RoutedEventArgs e)=>discovery?.Cancel();
 public void Shutdown()=>discovery?.Cancel();
 public void ShowPrivatePreview(){if(!MonitorTabs.Items.Contains(PrivateTab))MonitorTabs.Items.Add(PrivateTab);PrivateTab.Visibility=Visibility.Visible;MonitorTabs.SelectedItem=PrivateTab;}
 public async Task<object> RunAutomaticDirectorySmokeAsync()
 {
  if(store is null)throw new InvalidOperationException("Synthetic store required");
  var original=DirectoryReader;int attempts=0;
  try{
   bool simplified=FindName("AutoReceiveOption") is null&&FindName("DirectoryConsent") is null&&!DirectoryAdvanced.IsExpanded&&MonitorTabs.Items.Count==1&&!MonitorTabs.Items.Contains(PrivateTab);
   if(!simplified)throw new InvalidOperationException("Redundant controls still visible in normal monitor UI");
   DirectoryReader=async(pid,recent,row,status,token)=>{attempts++;await Task.Delay(20,token);row(new("auto_fixture@chatroom","合成自动群名","LoginSessionIds"));return new(true,0,1,1,0,0,false,true,true);};
   await ObserveClientAsync(42,100);await ObserveClientAsync(42,100);
   var discovered=store.MonitorTargets().Single(x=>x.TargetId=="auto_fixture@chatroom");
   if(attempts!=1||discovered.IsEnabled||discovered.DisplayName!="合成自动群名")throw new InvalidOperationException("Automatic metadata policy or new-group default mismatch");
   DirectoryReader=(pid,recent,row,status,token)=>{attempts++;return Task.FromResult(new GroupDirectoryReport(true,0,0,0,0,0,false,true,true));};
   await ObserveClientAsync(43,200);await ObserveClientAsync(43,200);
   if(attempts!=2||!DirectoryStatus.Text.Contains("没有取得",StringComparison.Ordinal))throw new InvalidOperationException("Empty metadata result or client restart policy mismatch");
   return new{SyntheticOnly=true,NativeReaderInvoked=false,Attempts=attempts,OncePerClient=true,NewGroupsRemainClosed=true,EmptyResultExplicit=true,GlobalReceptionSwitchVisible=false,RepeatedPermissionCheckboxVisible=false};
  }finally{DirectoryReader=original;}
 }
 public object RunSyntheticSmoke(){if(store is null)throw new InvalidOperationException("No test store");var group=store.SaveMonitor(new(ConversationKind.Group,"synthetic@chatroom","合成测试群",Source:"Synthetic"),null);var person=store.SaveMonitor(new(ConversationKind.Direct,"wxid_synthetic","合成私聊用户",Source:"Synthetic"),null);group=store.SaveMonitor(group with{Preference=MonitorPreference.Enabled},group.Revision);store.SaveMonitor(person with{Preference=MonitorPreference.Paused},person.Revision);Refresh();return new{Groups=store.MonitorTargets().Count(x=>x.Kind==ConversationKind.Group),PrivateUsers=store.MonitorTargets().Count(x=>x.Kind==ConversationKind.Direct),RealDirectoryVerified=false,RealPrivateReceptionVerified=false,AutomaticallyStarted=false};}
 public async Task<object> RunToggleIsolationSmokeAsync()
 {
  if(store is null)throw new InvalidOperationException("No test store");
  MonitorTabs.SelectedIndex=0;GroupList.StartBringIntoView();await Task.Delay(100);
  var other=store.SaveMonitor(new(ConversationKind.Group,"other_synthetic@chatroom","合成关闭群",Source:"Synthetic"),null);
  for(int n=0;n<12;n++){
   refreshing=true;var all=store.MonitorTargets().Where(x=>x.Kind==ConversationKind.Group);if(n%2==0)all=all.Reverse();GroupList.ItemsSource=all.Select(x=>new TargetRow(x,x.IsEnabled?"合成开启":"合成关闭")).ToArray();refreshing=false;
   await Task.Delay(40);
   var untouched=store.MonitorTargets().Single(x=>x.TargetId==other.TargetId);
   if(untouched.Preference!=MonitorPreference.Closed||untouched.Revision!=other.Revision)throw new InvalidOperationException("列表重绑定改变了未操作群的开关。");
  }
  Refresh();GroupList.StartBringIntoView();await Task.Delay(100);UpdateLayout();
  var current=store.MonitorTargets().Where(x=>x.Kind==ConversationKind.Group).ToArray();
  int index=Array.FindIndex(current,x=>x.TargetId=="synthetic@chatroom");
  if(GroupList.ContainerFromIndex(index) is not DependencyObject container)throw new InvalidOperationException("缺少可测试的群开关容器。");
  ToggleSwitch? FindToggle(DependencyObject node){if(node is ToggleSwitch toggle)return toggle;for(int n=0;n<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node);n++){var found=FindToggle(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node,n));if(found!=null)return found;}return null;}
  var control=FindToggle(container)??throw new InvalidOperationException("未找到合成开关。");control.IsOn=false;await Task.Delay(60);
  if(store.MonitorTargets().Single(x=>x.TargetId=="synthetic@chatroom").IsEnabled)throw new InvalidOperationException("所操作的群未关闭。");
  if(store.MonitorTargets().Single(x=>x.TargetId==other.TargetId).Revision!=other.Revision)throw new InvalidOperationException("开关联动修改了另一群。");
  return new{SyntheticOnly=true,Rebindings=12,UnoperatedGroupUnchanged=true,OperatedGroupClosed=true};
 }
}
