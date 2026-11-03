using MessageAssistant.Core;
using MessageAssistant.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace MessageAssistant;
public sealed partial class MainWindow
{
 private readonly bool _manualEntry;
 private PasteDraft? _pasteDraft;
 private string _manualGroup="";
 private bool _pasteSaving;
 private void ConfigureManualEntry()
 {
  foreach(var item in Navigation.Items.OfType<ListBoxItem>())
  {string? route=item.Tag?.ToString();item.Visibility=route is "overview" or "messages" or "settings"?Visibility.Visible:Visibility.Collapsed;}
  foreach(var button in new FrameworkElement[]{RuleSettingsTab,PlayFlat,PlayTail})button.Visibility=Visibility.Collapsed;
  MarketMacau.Content=MarketMacau.Tag="新澳门";MarketNewMacau.Content=MarketNewMacau.Tag="香港";
  ReviewMarketBox.Items.Clear();foreach(string name in new[]{"全部彩种","新澳门","香港","待确认"})ReviewMarketBox.Items.Add(new ComboBoxItem{Content=name,Tag=name=="全部彩种"?"":name});
  if(Store.Query(limit:-1).Any(x=>x.ClassificationMarket=="澳门"))ReviewMarketBox.Items.Add(new ComboBoxItem{Content="澳门（历史）",Tag="澳门"});ReviewMarketBox.SelectedIndex=0;
  OverviewGroupBox.MaxLength=256;GroupSearchBox.MaxLength=256;
  InputMode.SelectedIndex=1;SavedPasteGroups.ItemsSource=Store.ManualGroups();
  Store.SaveAutoReceiveConfiguredGroups(false);SelectPage("overview");CompactReceptionText.Text="本地粘贴录入";
 }
 private void ManualGroupChanged()
 {
  if(_manualDashboard!=null)return;
  _pasteDraft=null;InputText.Text="";
 }
 private void SavedPasteGroupChanged(object sender,SelectionChangedEventArgs e)
 {if(SavedPasteGroups.SelectedItem is string group)InputGroup.Text=group;}
 private void PreviewPasteInput()
 {
  if(_manualSession is null)throw new InvalidOperationException("请先在右侧创建或选择会话。");
  var draft=Service.PreviewPaste(InputText.Text,_manualSession.Name,InputMode.SelectedIndex==1,_manualSession.Id);
  DisplayBatch(draft.Rows);_pasteDraft=draft;
  decimal sum=draft.Rows.Where(x=>x.Result.IsRecognized).Sum(x=>x.Result.Items.Sum(i=>i.Amount));
  PreviewCategory.Text=$"本次可计入 {sum:0.##} 元";
  PreviewEvidence.Text=$"当前会话：{draft.Group} · {draft.Rows.Count}条 · 待处理{draft.Rows.Count(x=>!x.Result.IsRecognized)}条。尚未入账。";
  PreviewWarnings.Text=Service.PreviouslyPasted(draft)?"本会话已有相同原文；确认时会询问是否作为新增下注追加。":"重复号码和重复行按实际次数累计；不明确的记录保存为待处理。";
 }
 private async Task CommitPasteInputAsync()
 {
  if(_pasteSaving)return;_pasteSaving=true;
  try
  {
   if(_pasteDraft is null||_previewContext!=InputContext)throw new InvalidOperationException("请先识别预览，核对当前群和金额后再确认入账。");
   var draft=_pasteDraft;
   if(Service.PreviouslyPasted(draft))
   {
    var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="本会话已有相同下注内容",Content="如果是客户再次下单，请选择追加；如果是误重复粘贴，请取消。",PrimaryButtonText="作为新下注追加",CloseButtonText="取消"};
    if(await DialogPresentation.ShowAsync(dialog)!=ContentDialogResult.Primary)return;
   }
   if(!ReferenceEquals(draft,_pasteDraft)||_previewContext!=InputContext)throw new InvalidOperationException("群或内容已变化，请重新预览。");
   var results=Service.CommitPaste(draft);_pasteDraft=null;_lastSavedId=results.Last().Message.Id;
   UpdateCounts();SavedPasteGroups.ItemsSource=Store.ManualGroups();RefreshOverviewConversations();
   var filter=new OverviewFilter(OverviewTime.Day(OverviewTime.LocalNow.Date),"今天",SessionScope);
   var group=Store.GetOverviewWorkspace(filter);
   PasteGroupSummary.Text=$"{draft.Group} · 今日已计入{group.Numbers.IncludedMessages}条 · {group.Numbers.CombinedAmount:0.##}元 · 待处理{group.Numbers.ExcludedMessages}条";
   Notice.IsOpen=false;
   PreviewEvidence.Text=$"当前会话：{draft.Group} · 本批已保存{results.Count}条。";
   PreviewWarnings.Text=draft.Rows.Any(x=>!x.Result.IsRecognized)?"未识别内容已保存为待处理，不计入金额。":"本批已登记；未写玩法仍按特码，明确平码/正码分别归类。";
   OverviewGroupBox.Text=SessionScope;RefreshOverviewConversations();RefreshManualSessions();await RefreshOverviewAsync();
  }
  catch(Exception ex)when(ex is ArgumentException or InvalidOperationException){Show(ex.Message,true);}
  finally{_pasteSaving=false;}
 }
 private void PasteGroupOverviewClick(object sender,RoutedEventArgs e)
 {
  if(string.IsNullOrWhiteSpace(InputGroup.Text)){Show("请先选择当前群。",true);return;}
  OverviewGroupBox.Text=SessionScope;RefreshOverviewConversations();_overviewMarket="";_overviewPlay="";ClassificationSegments();SelectPage("overview");
 }
 internal async Task<object> RunPasteWorkflowSmokeAsync(string directory)
 {
  if(!_manualEntry||_manualDashboard is null)throw new InvalidOperationException("Manual dashboard required");
  await Task.Delay(400);
  async Task SessionDialog(bool rename,string name,string capture)
  {
   DialogPresentation.Capture=async dialog=>{
    if(dialog.Content is not StackPanel content||content.Children.OfType<TextBox>().FirstOrDefault() is not{} input)throw new Exception("Missing session name editor");
    input.Text=name;await Task.Delay(100);await CaptureRootAsync(directory,capture);
    var primary=FindVisualName(dialog,"PrimaryButton") as Button??throw new Exception("Missing primary dialog action");
    var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(primary);((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();await Task.Delay(150);
   };
   try{await EditManualSessionAsync(rename);}finally{DialogPresentation.Capture=null;}
   if(_manualSession?.Name!=name)throw new Exception("Session dialog did not apply");
  }
  await SessionDialog(false,"会话A（合成）","session-create.png");var a=_manualSession!;
  var b=Store.SaveManualSession(null,"会话B（合成）");
  SelectManualSession(a);InputText.Text="08.16个15米\n44各5米，44=30米\n未知下注";await Task.Delay(100);PreviewPasteInput();
  if(_pasteDraft is null||Store.Stats().Total!=0||!PreviewCategory.Text.Contains("65"))throw new Exception("Preview mismatch or write");
  await CommitPasteInputAsync();await CommitPasteInputAsync();if(Store.Stats().Total!=3)throw new Exception("Double click duplicated");
  SelectManualSession(b);if(InputText.Text.Length!=0)throw new Exception("Stale session draft");InputText.Text="08各100";await Task.Delay(100);PreviewPasteInput();await CommitPasteInputAsync();
  SelectManualSession(a);await SessionDialog(true,"工作群A（已改名）","session-rename.png");a=_manualSession!;
  var totals=Store.GetOverviewWorkspace(new(null,"A",a.Scope));if(totals.Numbers.CombinedAmount!=65||totals.Statistics.Stats.Total!=3)throw new Exception("Session isolation/rename failed");
  InputText.Text="08各10";await Task.Delay(100);PreviewPasteInput();await Task.Delay(300);Root.UpdateLayout();
  if(_page!="overview"||_manualDashboard.Visibility!=Visibility.Visible||InputText.ActualHeight<80||NumberGrid.ActualHeight<=0)throw new Exception("Input and overview must share one page");
  if(!Navigation.Items.OfType<ListBoxItem>().Where(x=>x.Visibility==Visibility.Visible).Select(x=>x.Tag?.ToString()).SequenceEqual(new[]{"overview","messages","settings"}))throw new Exception("Separate paste navigation remains");
  InputText.Text="平码49/30\n正码08各5";await Task.Delay(100);PreviewPasteInput();await CommitPasteInputAsync();
  PlayPlain.IsChecked=true;PlayClick(PlayPlain,new());await Task.Delay(350);
  if(_numberBoardSnapshot?.NumberAmount!=35||_numberBoardSnapshot.Filter.Play!="平码"||PlayPlain.Visibility!=Visibility.Visible)throw new Exception("Plain overview classification or filter failed");
  await CaptureRootAsync(directory,"play-plain.png");
  PlaySpecial.IsChecked=true;PlayClick(PlaySpecial,new());await Task.Delay(350);if(_numberBoardSnapshot?.NumberAmount!=65)throw new Exception("Special amount mixed with plain");await CaptureRootAsync(directory,"play-special.png");
  _allPlayButton!.IsChecked=true;PlayClick(_allPlayButton,new());await Task.Delay(350);if(_numberBoardSnapshot?.NumberAmount!=100)throw new Exception("All-play total incorrect");
  await CaptureRootAsync(directory,"paste-entry.png");await CaptureRootAsync(directory,"paste-group-overview.png");
  InputText.Text="香港49/12";await Task.Delay(100);PreviewPasteInput();await CommitPasteInputAsync();
  MarketNewMacau.IsChecked=true;MarketClick(MarketNewMacau,new());await Task.Delay(350);if(_numberBoardSnapshot?.NumberAmount!=12||_numberBoardSnapshot.Filter.Market!="香港")throw new Exception("Hong Kong filter mixed markets");await CaptureRootAsync(directory,"market-hongkong.png");
  MarketMacau.IsChecked=true;MarketClick(MarketMacau,new());await Task.Delay(350);if(_numberBoardSnapshot?.NumberAmount!=100||_numberBoardSnapshot.Filter.Market!="新澳门")throw new Exception("New Macau filter/default incorrect");
  _overviewMarket="";ClassificationSegments();
  SelectPage("messages");RefreshMessages();ReviewPlayBox.SelectedIndex=2;await Task.Delay(250);if(_shown.Count!=2||_shown.Any(x=>x.ClassificationPlay!="平码"))throw new Exception("Message play filter failed");await CaptureRootAsync(directory,"paste-records.png");
  ReviewPlayBox.SelectedIndex=0;ReviewMarketBox.SelectedItem=ReviewMarketBox.Items.OfType<ComboBoxItem>().Single(x=>x.Tag?.ToString()=="香港");await Task.Delay(200);if(_shown.Count!=1||_shown[0].ClassificationMarket!="香港")throw new Exception("Hong Kong message filter failed");await CaptureRootAsync(directory,"market-records.png");
  SelectPage("parser");ParserPage.AssertCurrentMarkets();await Task.Delay(200);await CaptureRootAsync(directory,"market-settings.png");
  string backup=Path.Combine(directory,"manual-backup.db");Store.Backup(backup);
  long beforeRestore=Store.Stats().Total;var prior=Store.RestoreBackup(backup,resumeConfiguredReception:false);
  if(Store.Stats().Total!=beforeRestore||!File.Exists(prior)||Store.AutoReceiveConfiguredGroups())throw new Exception("Manual backup restore failed");
  return new{Success=true,SyntheticOnly=true,BackupRestore=true,NoWeChat=true,InputAndOverviewTogether=true,RightSessionList=true,CreateAndRenameDialogsApplied=true,PreviewReadOnly=true,DoubleClickIdempotent=true,SessionSwitchClearsDraft=true,RenamePreservesAmount=true,SessionIsolation=true,PlainSpecialFilters=true,MessagePlayFilter=true,CurrentMarkets=true,DefaultNewMacau=true,HongKongAmount=12,HongKongAliasSettings=true,Saved=7,SessionAAmount=112,PlainAmount=35,SpecialAmount=65};
 }
}
