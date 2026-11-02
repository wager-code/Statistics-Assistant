using MessageAssistant.Core;
using MessageAssistant.Storage;
using MessageAssistant.Receiving;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace MessageAssistant;
public sealed partial class MonitorWorkspace:UserControl
{
 private MessageStore? store;private MonitorTarget? selected;private bool refreshing;
 private string? renderedTargetKey,renderedAlias;
 private GroupDirectoryCoordinator? directoryFlow;
 private Func<bool> accountGrant=()=>true;
 private IWeChatProcessLocator clientLocator=new WeChatProcessLocator();
 public void SetClientLocator(IWeChatProcessLocator clients){clientLocator=clients;}
 public void SetAccountGuard(Func<bool> guard){accountGrant=guard;if(directoryFlow!=null)directoryFlow.GrantIsCurrent=guard;}
 internal Func<int,bool,Action<GroupDirectoryEntry>,Action<string>,CancellationToken,Task<GroupDirectoryReport>> DirectoryReader {get=>directoryFlow!.ReadDirectory;set=>directoryFlow!.ReadDirectory=value;}
 internal Func<int,string[],CancellationToken,Task<GroupNamesReport>> NameReader {get=>directoryFlow!.ReadNames;set=>directoryFlow!.ReadNames=value;}
 public event Action? ConfigurationChanged;
 public event Action? DiagnosticsRequested;
 public event Action<MonitorTarget>? OpenRecords;
 private readonly HashSet<string> activeRooms=new(StringComparer.Ordinal);
 private sealed record TargetRow(MonitorTarget Target,string ReceptionStatus,string DataStatus="")
 {
  public string Heading=>Target.Heading;public string Detail=>Target.TargetId;
  public string Name=>string.IsNullOrWhiteSpace(Target.DisplayName)?"名称未获取":Target.DisplayName;
  public string Alias=>string.IsNullOrWhiteSpace(Target.LocalAlias)?"—":Target.LocalAlias;
  public string Metadata=>Name+"\n"+Target.TargetId+(DataStatus.Length==0?"":"\n"+DataStatus);
  public string StatusColor=>ReceptionStatus=="正在接收"?"#168564":"#5D7365";
  public bool IsEnabled=>Target.IsEnabled;public string SwitchLabel=>Target.Heading+" · "+Target.TargetId+" · 监控开关";
  public string MoreLabel=>Target.Heading+" · 备注与管理";
 }
 public void SetRuntimeState(string state,IEnumerable<string> rooms){var next=rooms.ToArray();bool changed=!activeRooms.SetEquals(next);activeRooms.Clear();foreach(var room in next)activeRooms.Add(room);RuntimeStatus.Text=state;if(changed)Refresh();}
 public MonitorWorkspace(){InitializeComponent();}
 public void Configure(MessageStore source){
  if(store!=source||directoryFlow is null){if(directoryFlow!=null){directoryFlow.RecordsChanged-=Refresh;directoryFlow.Changed-=RenderDirectory;directoryFlow.Shutdown();}directoryFlow=MonitoringComposition.CreateDirectory(source,accountGrant,clientLocator);directoryFlow.RecordsChanged+=Refresh;directoryFlow.Changed+=RenderDirectory;}
  store=source;Refresh();RenderDirectory(directoryFlow.State);if(!accountGrant())DirectoryStatus.Text="当前账号尚未确认，历史未绑定群配置已隔离；确认后再获取当前账号名单。";
 }
 private void RenderDirectory(GroupDirectoryState state){DirectoryStatus.Text=state.Status+(state.NextAttemptAt is{} next?$" 下次自动尝试 {next.ToLocalTime():HH:mm}。":"");DirectoryTechnical.Text=state.Technical;DiscoverButton.IsEnabled=AdvancedDiscoverButton.IsEnabled=!state.IsBusy&&accountGrant();StopDirectoryButton.IsEnabled=state.IsBusy;RenderDirectorySummary();}
 private void RenderDirectorySummary(){if(store is null||!accountGrant())return;var groups=store.MonitorTargets().Where(x=>x.Kind==ConversationKind.Group).ToArray();DirectorySummary.Text=$"当前账号已保存{groups.Length}个群 · 本轮获取{groups.Count(x=>directoryFlow?.WasSeenThisRound(x.TargetId)==true)}个"+(directoryFlow?.State.LastSuccessfulAt is{} at?$" · 上次更新 {at.ToLocalTime():MM-dd HH:mm}":"");}
 private void Refresh()
 {
  if(store is null)return;refreshing=true;
  try{
   var all=store.MonitorTargets();
   if(!accountGrant()){
    GroupList.ItemsSource=Array.Empty<TargetRow>();PrivateList.ItemsSource=Array.Empty<TargetRow>();selected=null;RenderSelection();MonitorTabs.IsEnabled=false;
    GroupEmpty.Visibility=PrivateEmpty.Visibility=Visibility.Visible;GroupEmpty.Text="当前账号尚未确认，历史群不会显示为当前微信群。";PrivateEmpty.Text="当前账号尚未确认，历史联系人配置已保留。";
    GroupListSummary.Text=PrivateListSummary.Text="等待确认当前账号";DirectorySummary.Text=$"历史未绑定群配置{all.Count(x=>x.Kind==ConversationKind.Group)}个 · 当前账号名单尚未读取";return;
   }
   MonitorTabs.IsEnabled=true;
   var groups=all.Where(x=>x.Kind==ConversationKind.Group).ToArray();var people=all.Where(x=>x.Kind==ConversationKind.Direct).ToArray();
   GroupTab.Header=$"群聊  {groups.Length}";PrivateTab.Header=$"联系人  {people.Length}";
   void Chips(ToggleButton a,ToggleButton b,ToggleButton c,MonitorTarget[] rows,int selectedIndex){a.Content=$"全部  {rows.Length}";b.Content=$"已开启  {rows.Count(x=>x.IsEnabled)}";c.Content=$"未开启  {rows.Count(x=>!x.IsEnabled)}";var chips=new[]{a,b,c};for(int i=0;i<chips.Length;i++){var chosen=i==selectedIndex;chips[i].IsChecked=chosen;chips[i].Background=Brush(chosen?0xE1F3ECu:0xFFFFFFu);chips[i].Foreground=Brush(chosen?0x00865Du:0x111827u);}}
   Chips(GroupAllChip,GroupEnabledChip,GroupClosedChip,groups,GroupStateFilter.SelectedIndex);Chips(PrivateAllChip,PrivateEnabledChip,PrivateClosedChip,people,PrivateStateFilter.SelectedIndex);
   var visible=MonitorTargetList.Filter(groups,ConversationKind.Group,GroupSearch.Text,(MonitorListState)GroupStateFilter.SelectedIndex);
   var visiblePeople=MonitorTargetList.Filter(people,ConversationKind.Direct,PrivateSearch.Text,(MonitorListState)PrivateStateFilter.SelectedIndex);
   var groupRows=visible.Select(x=>new TargetRow(x,activeRooms.Contains(x.TargetId)&&x.IsEnabled?"正在接收":x.IsEnabled?"等待连接":"未开启",GroupDirectoryPresentation.Describe(x,directoryFlow?.WasSeenThisRound(x.TargetId)==true,directoryFlow?.NameWasReadThisRound(x.TargetId)==true))).ToArray();
   var privateRows=visiblePeople.Select(x=>new TargetRow(x,!ConversationReceptionProfile.PrivateRuntimeValidated?"待私聊接入验收，暂不采集":activeRooms.Contains(x.TargetId)&&x.IsEnabled?"正在接收":x.IsEnabled?"等待连接":"未开启")).ToArray();
   GroupList.ItemsSource=groupRows;PrivateList.ItemsSource=privateRows;
   GroupEmpty.Visibility=visible.Length==0?Visibility.Visible:Visibility.Collapsed;GroupEmpty.Text=groups.Length==0?"尚无群信息，请刷新群列表。":"没有匹配的群，请清除搜索词或改选“全部”。";
   PrivateEmpty.Visibility=visiblePeople.Length==0?Visibility.Visible:Visibility.Collapsed;PrivateEmpty.Text=people.Length==0?"尚未添加联系人，可在下方按实际用户ID添加。":"没有匹配的联系人，请清除搜索词或改选“全部”。";
   static string Counts(MonitorTarget[] total,int shown)=>$"共{total.Length}个 · 已开启{total.Count(x=>x.IsEnabled)}个 · 未开启{total.Count(x=>!x.IsEnabled)}个 · 当前显示{shown}个";
   GroupListSummary.Text=Counts(groups,visible.Length);PrivateListSummary.Text=Counts(people,visiblePeople.Length);
   RenderDirectorySummary();
   var currentRows=ReferenceEquals(MonitorTabs.SelectedItem,PrivateTab)?privateRows:groupRows;
   var current=selected is null?null:currentRows.SingleOrDefault(x=>x.Target.Key==selected.Key);
   selected=current?.Target;
   if(current!=null){if(ReferenceEquals(MonitorTabs.SelectedItem,PrivateTab))PrivateList.SelectedItem=current;else GroupList.SelectedItem=current;}
   RenderSelection();
  }finally{refreshing=false;}
 }
 private void RenderSelection(){SelectedTarget.Text=selected?.Detail??"先选择当前列表中的一个群或联系人。";if(renderedTargetKey!=selected?.Key||renderedAlias!=selected?.LocalAlias){AliasInput.Text=selected?.LocalAlias??"";renderedTargetKey=selected?.Key;renderedAlias=selected?.LocalAlias;}OpenTargetButton.IsEnabled=SaveAliasButton.IsEnabled=RemoveTargetButton.IsEnabled=AliasInput.IsEnabled=selected!=null;}
 private void MonitorFiltersLoaded(object sender,RoutedEventArgs e){if(store!=null&&!refreshing)Refresh();}
 private void GroupSearchChanged(object sender,TextChangedEventArgs e){if(store!=null&&!refreshing)Refresh();}
 private void MonitorFilterChanged(object sender,SelectionChangedEventArgs e){if(store!=null&&!refreshing)Refresh();}
 private void MonitorTabChanged(object sender,SelectionChangedEventArgs e){if(store!=null&&!refreshing)Refresh();}
 private void RefreshClick(object sender,RoutedEventArgs e){try{Refresh();}catch(Exception ex){MonitorStatus.Text=Error(ex);}}
 private static string Error(Exception ex)=>ex is ArgumentException or InvalidOperationException or InvalidDataException?ex.Message:$"操作未完成（0x{ex.HResult:X8}）。";
 private void TargetToggled(object sender,RoutedEventArgs e)
 {
  if(refreshing||store is null||sender is not ToggleSwitch toggle||toggle.DataContext is not TargetRow row)return;var target=row.Target;
  if(toggle.IsOn==target.IsEnabled)return;
  try{var saved=store.SaveMonitor(target with{Preference=toggle.IsOn?MonitorPreference.Enabled:MonitorPreference.Closed},target.Revision);selected=saved;Refresh();MonitorStatus.Text=$"{saved.Heading}的监控开关已保存，其他群和联系人配置不变。";ConfigurationChanged?.Invoke();}catch(Exception ex){MonitorStatus.Text=Error(ex);Refresh();}
 }
 private void AddPrivateClick(object sender,RoutedEventArgs e)
 {
  if(store is null)return;try{selected=store.SaveMonitor(new(ConversationKind.Direct,PrivateId.Text.Trim(),PrivateName.Text.Trim()),null);Refresh();MonitorStatus.Text="联系人已添加，默认关闭；可按名称、备注或ID查找。私聊接收仍待验收。";}catch(Exception ex){MonitorStatus.Text=Error(ex);}
 }
 private void SelectedTargetChanged(object sender,SelectionChangedEventArgs e){if(refreshing)return;var current=ReferenceEquals(MonitorTabs.SelectedItem,PrivateTab)?PrivateList:GroupList;if(!ReferenceEquals(sender,current))return;selected=(current.SelectedItem as TargetRow)?.Target;RenderSelection();}
 private void TargetMoreClick(object sender,RoutedEventArgs e)
 {
  if(sender is not Button{DataContext:TargetRow row})return;
  var list=ReferenceEquals(MonitorTabs.SelectedItem,PrivateTab)?PrivateList:GroupList;
  list.SelectedItem=row;selected=row.Target;RenderSelection();TargetManagement.Visibility=Visibility.Visible;TargetManagement.IsExpanded=true;
 }
 private void ManagementCollapsed(Expander sender,ExpanderCollapsedEventArgs e)=>TargetManagement.Visibility=Visibility.Collapsed;
 private static Microsoft.UI.Xaml.Media.SolidColorBrush Brush(uint rgb)=>new(Microsoft.UI.ColorHelper.FromArgb(255,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
 private void GroupFilterChipClick(object sender,RoutedEventArgs e){if(sender is FrameworkElement{Tag:string index})GroupStateFilter.SelectedIndex=int.Parse(index);Refresh();}
 private void PrivateFilterChipClick(object sender,RoutedEventArgs e){if(sender is FrameworkElement{Tag:string index})PrivateStateFilter.SelectedIndex=int.Parse(index);Refresh();}
 private async void AddPrivateDialogClick(object sender,RoutedEventArgs e)
 {
  if(store is null)return;
  var name=new TextBox{Header="联系人名称（选填）",MaxLength=100};var id=new TextBox{Header="实际用户ID",PlaceholderText="输入实际用户ID，不是昵称",MaxLength=255};var alias=new TextBox{Header="本地备注（选填）",MaxLength=100};var error=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Firebrick)};
  var body=new StackPanel{Spacing=14};body.Children.Add(name);body.Children.Add(id);body.Children.Add(alias);body.Children.Add(new TextBlock{Text="添加后默认关闭；私聊接入待验收。",TextWrapping=TextWrapping.Wrap});body.Children.Add(error);
  var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="添加联系人",Content=body,PrimaryButtonText="添加联系人",CloseButtonText="取消",DefaultButton=ContentDialogButton.Primary};
  dialog.PrimaryButtonClick+=(_,args)=>{try{var target=new MonitorTarget(ConversationKind.Direct,id.Text.Trim(),name.Text.Trim()){LocalAlias=alias.Text.Trim()};MonitorTarget.Validate(target);selected=store.SaveMonitor(target,null);Refresh();}catch(Exception ex){error.Text=Error(ex);args.Cancel=true;}};
  await DialogPresentation.ShowAsync(dialog);
 }
 internal void PreviewAddContactDialog()=>AddPrivateDialogClick(this,new());
 private void SaveAliasClick(object sender,RoutedEventArgs e){if(store is null||selected is null){MonitorStatus.Text="请先选择一个群或私聊用户。";return;}try{selected=store.SaveMonitor(selected with{LocalAlias=AliasInput.Text.Trim()},selected.Revision);Refresh();MonitorStatus.Text="本地备注已保存，自动刷新不会覆盖此备注。";}catch(Exception ex){MonitorStatus.Text=Error(ex);}}
 public int ImportCurrentSessionDirectory(string path)=>directoryFlow?.ImportCurrentSessionDirectory(path)??throw new InvalidOperationException("数据库未打开。");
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
 private Task DiscoverManuallyAsync(bool recent)=>directoryFlow?.RefreshAsync(recent)??Task.CompletedTask;
 public Task ObserveClientAsync(int pid,long started)=>directoryFlow?.ObserveClientAsync(new(pid,started))??Task.CompletedTask;
 private void OpenDiagnosticsClick(object sender,RoutedEventArgs e)=>DiagnosticsRequested?.Invoke();
 private void OpenRecordsClick(object sender,RoutedEventArgs e){if(selected is null){MonitorStatus.Text="请先选择一个群或私聊用户。";return;}OpenRecords?.Invoke(selected);}
 private void OpenPrivateClick(object sender,RoutedEventArgs e)=>ShowPrivatePreview();
 private void StopDirectoryClick(object sender,RoutedEventArgs e)=>directoryFlow?.Cancel();
 public void Shutdown()=>directoryFlow?.Shutdown();
 public void SuspendForAccountChange(){directoryFlow?.Shutdown();Refresh();DirectoryStatus.Text="账号尚未确认，历史配置保留，暂不作为当前账号群名单。";}
 public void RefreshSavedList(){Refresh();if(directoryFlow!=null)RenderDirectory(directoryFlow.State);}
 public void ShowPrivatePreview(){if(!MonitorTabs.Items.Contains(PrivateTab))MonitorTabs.Items.Add(PrivateTab);PrivateTab.Visibility=Visibility.Visible;MonitorTabs.SelectedItem=PrivateTab;}
 public async Task<object> RunUnconfirmedDirectorySmokeAsync()
 {
  if(store is null)throw new InvalidOperationException("Synthetic store required");
  var before=store.MonitorTargets();var savedGrant=accountGrant;
  try{
   SetAccountGuard(()=>false);RefreshSavedList();await ObserveClientAsync(41,99);
   if(((System.Collections.IEnumerable)GroupList.ItemsSource).Cast<TargetRow>().Any()||((System.Collections.IEnumerable)PrivateList.ItemsSource).Cast<TargetRow>().Any()||MonitorTabs.IsEnabled||DiscoverButton.IsEnabled||!before.SequenceEqual(store.MonitorTargets()))throw new InvalidOperationException("Unconfirmed account exposed old monitor targets or changed data");
   return new{SyntheticOnly=true,UnconfirmedLegacyRowsNotShownAsCurrent=true,OldMonitorPreferencesRetained=true,NativeReaderInvoked=false};
  }finally{SetAccountGuard(savedGrant);RefreshSavedList();}
 }
 public async Task<object> RunAutomaticDirectorySmokeAsync()
 {
  if(store is null)throw new InvalidOperationException("Synthetic store required");
  var original=DirectoryReader;var originalNames=NameReader;int attempts=0,nameAttempts=0;
  try{
   bool simplified=FindName("AutoReceiveOption") is null&&FindName("DirectoryConsent") is null&&!DirectoryAdvanced.IsExpanded&&MonitorTabs.Items.Count==2&&MonitorTabs.Items.Contains(PrivateTab);
   if(!simplified)throw new InvalidOperationException("Redundant controls still visible in normal monitor UI");
   DirectoryReader=async(pid,recent,row,status,token)=>{attempts++;await Task.Delay(20,token);row(new("auto_fixture@chatroom","","LoginSessionIds"));return new(true,0,1,1,0,0,false,true,true);};
   NameReader=(pid,ids,token)=>{nameAttempts++;if(ids.Length!=1||ids[0]!="auto_fixture@chatroom")throw new InvalidOperationException("Synthetic scope leaked");return Task.FromResult(new GroupNamesReport(true,1,new Dictionary<string,string>{{ids[0],"合成自动群名"}},1,true,true));};
   await ObserveClientAsync(42,100);await ObserveClientAsync(42,100);
   var discovered=store.MonitorTargets().Single(x=>x.TargetId=="auto_fixture@chatroom");
   if(attempts!=1||nameAttempts!=1||discovered.IsEnabled||discovered.DisplayName!="合成自动群名"||discovered.NameSource!="ScopedContactNames")throw new InvalidOperationException("Automatic metadata policy or new-group default mismatch");
   var fresh=((System.Collections.IEnumerable)GroupList.ItemsSource).Cast<TargetRow>().Single(x=>x.Target.TargetId==discovered.TargetId);
   if(!fresh.DataStatus.Contains("本轮获取")||!fresh.DataStatus.Contains("名称本轮取得")||discovered.DirectorySeenAt is null||discovered.NameReadAt is null)throw new InvalidOperationException("Fresh metadata provenance was not shown");
   discovered=store.SaveMonitor(discovered with{Preference=MonitorPreference.Enabled,LocalAlias="保留合成备注"},discovered.Revision);
   DirectoryReader=(pid,recent,row,status,token)=>{attempts++;return Task.FromResult(new GroupDirectoryReport(true,0,0,0,0,0,false,true,true));};
   NameReader=(pid,ids,token)=>{nameAttempts++;throw new InvalidOperationException("Synthetic contact activity unavailable");};
   await ObserveClientAsync(43,200);await ObserveClientAsync(43,200);
   var retained=store.MonitorTargets().Single(x=>x.TargetId==discovered.TargetId);
   if(attempts!=2||nameAttempts!=1||!DirectoryStatus.Text.Contains("未查询历史群名单",StringComparison.Ordinal)||retained!=discovered)throw new InvalidOperationException("Failed name refresh changed saved metadata or client restart policy");
   var cached=((System.Collections.IEnumerable)GroupList.ItemsSource).Cast<TargetRow>().Single(x=>x.Target.TargetId==discovered.TargetId);
   if(!cached.DataStatus.Contains("已保存缓存")||cached.DataStatus.Contains("名称本轮取得"))throw new InvalidOperationException("Prior result still displayed as current");
   // A result outside the requested ID set must not create or rename a target.
   DirectoryReader=(pid,recent,row,status,token)=>{attempts++;row(new("auto_fixture@chatroom","","LoginSessionIds"));return Task.FromResult(new GroupDirectoryReport(true,0,1,1,0,0,false,true,true));};
   NameReader=(pid,ids,token)=>{nameAttempts++;return Task.FromResult(new GroupNamesReport(true,ids.Length,new Dictionary<string,string>{{"outside@chatroom","越界合成群"}},1,true,true));};
   await ObserveClientAsync(44,300);
   if(store.MonitorTargets().Any(x=>x.TargetId=="outside@chatroom")||store.MonitorTargets().Single(x=>x.TargetId==discovered.TargetId).DisplayName!=discovered.DisplayName)throw new InvalidOperationException("Out-of-scope names applied");
   var beforeIdle=store.MonitorTargets();int beforeAttempts=attempts;
   DirectoryReader=(pid,recent,row,status,token)=>{attempts++;throw new GroupDirectoryIdleException();};
   await ObserveClientAsync(45,400);await ObserveClientAsync(45,400);
   if(attempts!=beforeAttempts+1||!store.MonitorTargets().SequenceEqual(beforeIdle)||directoryFlow?.State.NextAttemptAt is null||!DirectoryStatus.Text.Contains("下次自动尝试")||!DirectorySummary.Text.Contains("上次更新")||!DiscoverButton.IsEnabled)throw new InvalidOperationException("Idle update did not retain saved names, retry timing or manual refresh");
   var idleRow=((System.Collections.IEnumerable)GroupList.ItemsSource).Cast<TargetRow>().Single(x=>x.Target.TargetId==discovered.TargetId);
   if(!idleRow.DataStatus.Contains("已保存缓存")||idleRow.Target.LocalAlias!="保留合成备注"||!idleRow.IsEnabled)throw new InvalidOperationException("Idle retry changed cached group presentation or switch");
   // Await the actual TextChanged result instead of assuming a 60ms dispatch.
   // Do not call Refresh here: the real event handler must produce the rows.
   async Task Search(string text,string[] ids){GroupSearch.Text=text;var until=DateTimeOffset.UtcNow+TimeSpan.FromSeconds(2);while(true){var shown=((System.Collections.IEnumerable)GroupList.ItemsSource).Cast<TargetRow>().Select(x=>x.Target.TargetId).OrderBy(x=>x,StringComparer.Ordinal).ToArray();if(shown.SequenceEqual(ids.OrderBy(x=>x,StringComparer.Ordinal)))return;if(DateTimeOffset.UtcNow>=until)throw new InvalidOperationException($"Group search result timed out: rows={shown.Length}, expected={ids.Length}, state={GroupStateFilter.SelectedIndex}, tab={MonitorTabs.SelectedIndex}");await Task.Delay(20);}}
   var unchanged=store.MonitorTargets();await Search("auto_fixture@chatroom",[discovered.TargetId]);
   await Search("__no_such_synthetic_group__",[]);await Search("保留合成备注",[discovered.TargetId]);
   await Search("__no_such_synthetic_group__",[]);if(!store.MonitorTargets().SequenceEqual(unchanged))throw new InvalidOperationException("Search modified monitor configuration");await Search("",unchanged.Where(x=>x.Kind==ConversationKind.Group).Select(x=>x.TargetId).ToArray());
   return new{SyntheticOnly=true,NativeReaderInvoked=false,Attempts=attempts,NameAttempts=nameAttempts,PollingDoesNotReenter=true,IdleRetryTimingAndCachedNamesVisible=true,NewGroupsRemainClosed=true,NamesBoundToExactId=true,FailurePreservesNamesAndSelection=true,OutOfScopeRejected=true,FreshAndCachedLabelsVerified=true,SearchByIdAndAliasVerified=true,SearchNeverChangesConfiguration=true,GlobalReceptionSwitchVisible=false,RepeatedPermissionCheckboxVisible=false};
  }finally{DirectoryReader=original;NameReader=originalNames;}
 }
 public object RunSyntheticSmoke(){if(store is null)throw new InvalidOperationException("No test store");var group=store.SaveMonitor(new(ConversationKind.Group,"synthetic@chatroom","合成测试群",Source:"Synthetic"),null);var person=store.SaveMonitor(new(ConversationKind.Direct,"wxid_synthetic","合成私聊用户",Source:"Synthetic"),null);group=store.SaveMonitor(group with{Preference=MonitorPreference.Enabled},group.Revision);store.SaveMonitor(person with{Preference=MonitorPreference.Paused},person.Revision);Refresh();return new{Groups=store.MonitorTargets().Count(x=>x.Kind==ConversationKind.Group),PrivateUsers=store.MonitorTargets().Count(x=>x.Kind==ConversationKind.Direct),RealDirectoryVerified=false,RealPrivateReceptionVerified=false,AutomaticallyStarted=false};}
 public async Task<object> RunListFiltersSmokeAsync()
 {
  if(store is null)throw new InvalidOperationException("Synthetic store required");
  var fixtures=new[]{
   new MonitorTarget(ConversationKind.Group,"filter_enabled@chatroom","同名工作群",MonitorPreference.Enabled,"Synthetic"){LocalAlias="工作群备注"},
   new MonitorTarget(ConversationKind.Group,"filter_closed@chatroom","同名工作群",Source:"Synthetic"),
   new MonitorTarget(ConversationKind.Group,"filter_paused@chatroom","同名工作群",MonitorPreference.Paused,"Synthetic"),
   new MonitorTarget(ConversationKind.Direct,"wxid_filter_enabled","同名联系人",MonitorPreference.Enabled,"Synthetic"){LocalAlias="客户备注"},
   new MonitorTarget(ConversationKind.Direct,"wxid_filter_closed","同名联系人",Source:"Synthetic")};
  static TargetRow[] Rows(ListView list)=>((System.Collections.IEnumerable)list.ItemsSource).Cast<TargetRow>().ToArray();
  async Task Changed(){await Task.Delay(75);}
  ToggleSwitch? Find(DependencyObject node){if(node is ToggleSwitch toggle)return toggle;for(int i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node);i++){var found=Find(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node,i));if(found!=null)return found;}return null;}
  async Task CloseVisible(ListView list,string id){var row=Rows(list).Single(x=>x.Target.TargetId==id);list.SelectedItem=row;list.ScrollIntoView(row);await Changed();UpdateLayout();if(list.ContainerFromItem(row) is not DependencyObject container)throw new InvalidOperationException("Filtered switch container missing");(Find(container)??throw new InvalidOperationException("Filtered switch missing")).IsOn=false;await Changed();}
  try{
   foreach(var fixture in fixtures)store.SaveMonitor(fixture,null);Refresh();var before=store.MonitorTargets();
   MonitorTabs.SelectedIndex=0;GroupSearch.Text="同名工作群";await Changed();
   if(Rows(GroupList).Length!=3)throw new InvalidOperationException("Same-name groups collapsed");
   GroupStateFilter.SelectedIndex=1;await Changed();if(Rows(GroupList).Single().Target.TargetId!="filter_enabled@chatroom")throw new InvalidOperationException("Enabled group filter failed");
   GroupStateFilter.SelectedIndex=2;await Changed();if(Rows(GroupList).Length!=2||Rows(GroupList).Any(x=>x.IsEnabled))throw new InvalidOperationException("Closed/paused group filter failed");
   GroupStateFilter.SelectedIndex=0;GroupSearch.Text="工作群备注";await Changed();if(Rows(GroupList).Length!=1)throw new InvalidOperationException("Group alias search failed");
   GroupSearch.Text="FILTER_ENABLED@CHATROOM";await Changed();GroupList.SelectedItem=Rows(GroupList).Single();await Changed();
   if(!OpenTargetButton.IsEnabled)throw new InvalidOperationException("Visible selection unavailable");
   var compactRow=Rows(GroupList).Single();TargetMoreClick(new Button{DataContext=compactRow},new());
   if(!TargetManagement.IsExpanded||selected?.Key!=compactRow.Target.Key||compactRow.Name!="同名工作群"||compactRow.Alias!="工作群备注"||compactRow.Metadata.Contains("彩种"))throw new InvalidOperationException("Compact row management or independent name/alias binding failed");
   TargetManagement.IsExpanded=false;
   AliasInput.Text="尚未保存的合成备注";GroupSearch.Text="filter_enabled@chatroom";await Changed();if(AliasInput.Text!="尚未保存的合成备注"||!store.MonitorTargets().SequenceEqual(before))throw new InvalidOperationException("Filtering erased or persisted an unsaved alias draft");
   GroupSearch.Text="__no_matching_group__";await Changed();if(Rows(GroupList).Length!=0||selected!=null||OpenTargetButton.IsEnabled||SaveAliasButton.IsEnabled||RemoveTargetButton.IsEnabled)throw new InvalidOperationException("Hidden group remains actionable");
   ShowPrivatePreview();PrivateSearch.Text="同名联系人";await Changed();if(Rows(PrivateList).Length!=2)throw new InvalidOperationException($"Contact name search failed: shown={Rows(PrivateList).Length}, expected={MonitorTargetList.Filter(store.MonitorTargets(),ConversationKind.Direct,PrivateSearch.Text,(MonitorListState)PrivateStateFilter.SelectedIndex).Length}, query={PrivateSearch.Text}, state={PrivateStateFilter.SelectedIndex}, tab={MonitorTabs.SelectedIndex}, loaded={PrivateSearch.IsLoaded}");
   PrivateStateFilter.SelectedIndex=1;await Changed();if(Rows(PrivateList).Single().Target.TargetId!="wxid_filter_enabled")throw new InvalidOperationException("Enabled private filter failed");
   PrivateStateFilter.SelectedIndex=2;await Changed();if(Rows(PrivateList).Single().Target.TargetId!="wxid_filter_closed")throw new InvalidOperationException("Closed private filter failed");
   PrivateSearch.Text="";await Changed();if(!Rows(PrivateList).Any(x=>x.Target.Preference==MonitorPreference.Paused))throw new InvalidOperationException("Paused contact omitted from not-enabled filter");
   PrivateStateFilter.SelectedIndex=0;PrivateSearch.Text="客户备注";await Changed();if(Rows(PrivateList).Length!=1)throw new InvalidOperationException("Contact alias search failed");
   PrivateSearch.Text=" WXID_FILTER_ENABLED ";await Changed();if(Rows(PrivateList).Length!=1)throw new InvalidOperationException("Contact ID search failed");
   PrivateSearch.Text="__no_matching_contact__";await Changed();if(Rows(PrivateList).Length!=0||PrivateEmpty.Visibility!=Visibility.Visible)throw new InvalidOperationException("Contact no-result state missing");
   if(!store.MonitorTargets().SequenceEqual(before))throw new InvalidOperationException("Search or filter changed monitoring preferences");
   // Group and private filters remain independent when switching tabs.
   PrivateStateFilter.SelectedIndex=1;PrivateSearch.Text="同名联系人";await Changed();
   if(!Rows(PrivateList).Single().ReceptionStatus.Contains("暂不采集"))throw new InvalidOperationException("Unvalidated private reception shown as live");
   var groupsBefore=store.MonitorTargets().Where(x=>x.Kind==ConversationKind.Group).ToArray();
   var otherBefore=store.MonitorTargets().Single(x=>x.TargetId=="wxid_filter_closed");
   await CloseVisible(PrivateList,"wxid_filter_enabled");
   if(Rows(PrivateList).Length!=0||store.MonitorTargets().Single(x=>x.TargetId=="wxid_filter_enabled").IsEnabled||!groupsBefore.SequenceEqual(store.MonitorTargets().Where(x=>x.Kind==ConversationKind.Group))||store.MonitorTargets().Single(x=>x.Key==otherBefore.Key)!=otherBefore)throw new InvalidOperationException("Private switch affected other targets or stayed in enabled results");
   MonitorTabs.SelectedIndex=0;GroupSearch.Text="同名工作群";GroupStateFilter.SelectedIndex=1;await Changed();
   if(PrivateStateFilter.SelectedIndex!=1||PrivateSearch.Text!="同名联系人")throw new InvalidOperationException("Group filtering reset contact controls");
   var peersBefore=store.MonitorTargets().Where(x=>x.Kind==ConversationKind.Direct).ToArray();
   await CloseVisible(GroupList,"filter_enabled@chatroom");
   if(Rows(GroupList).Length!=0||selected!=null||OpenTargetButton.IsEnabled||!peersBefore.SequenceEqual(store.MonitorTargets().Where(x=>x.Kind==ConversationKind.Direct)))throw new InvalidOperationException("Filtered group switch affected private targets or stale selection");
   return new{SyntheticOnly=true,NamesAliasesAndIdsSearchable=true,SameNameIdsRemainSeparate=true,EnabledClosedAndPausedFiltersVerified=true,GroupAndContactFiltersIndependent=true,SearchNeverChangesSavedConfiguration=true,HiddenSelectionsCleared=true,UnsavedAliasDraftPreservedWithoutWrite=true,FilteredGroupAndPrivateSwitchIsolationVerified=true,PrivateRuntimeGatePreserved=true};
  }finally{
   foreach(var fixture in fixtures){var saved=store.MonitorTargets().SingleOrDefault(x=>x.Key==fixture.Key);if(saved!=null)store.DeleteMonitor(saved);}
   GroupSearch.Text=PrivateSearch.Text="";GroupStateFilter.SelectedIndex=PrivateStateFilter.SelectedIndex=0;MonitorTabs.SelectedIndex=0;Refresh();await Changed();
  }
 }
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
  MonitorScroll.ChangeView(null,0,null);await Task.Delay(100);
  return new{SyntheticOnly=true,Rebindings=12,UnoperatedGroupUnchanged=true,OperatedGroupClosed=true};
 }
 internal async Task<string> RunRecordNavigationSmokeAsync(bool direct)
 {
  GroupSearch.Text="";if(direct)ShowPrivatePreview();else MonitorTabs.SelectedIndex=0;await Task.Delay(60);
  var list=direct?PrivateList:GroupList;var rows=((System.Collections.IEnumerable)list.ItemsSource).Cast<TargetRow>().ToArray();
  var row=rows.First(x=>x.Target.Kind==(direct?ConversationKind.Direct:ConversationKind.Group));list.SelectedItem=row;await Task.Delay(40);
  if(selected?.TargetId!=row.Target.TargetId)throw new InvalidOperationException("Conversation selection did not bind exact ID");OpenRecordsClick(this,new());return row.Target.TargetId;
 }
}
