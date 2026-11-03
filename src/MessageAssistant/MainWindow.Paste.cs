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
  {string? route=item.Tag?.ToString();item.Visibility=route is "input" or "overview" or "messages" or "settings"?Visibility.Visible:Visibility.Collapsed;}
  foreach(var button in new FrameworkElement[]{AlertSettingsTab,RuleSettingsTab,ReceiveSettingsTab,PlayPlain,PlayFlat,PlayTail})button.Visibility=Visibility.Collapsed;
  OverviewGroupBox.MaxLength=120;GroupSearchBox.MaxLength=120;
  InputMode.SelectedIndex=1;SavedPasteGroups.ItemsSource=Store.ManualGroups();
  SelectPage("input");RenderCompactConnection();
 }
 private void ManualGroupChanged()
 {
  string group=InputGroup.Text.Trim();if(group==_manualGroup)return;
  _manualGroup=group;_pasteDraft=null;InputText.Text="";
  Notice.IsOpen=false;
  if(group.Length>0){var data=Store.GetOverviewWorkspace(new(OverviewTime.Day(OverviewTime.LocalNow.Date),"今天",ConversationFilter.ExactName(group)));PasteGroupSummary.Text=$"{group} · 今日已计入{data.Numbers.IncludedMessages}条 · {data.Numbers.CombinedAmount:0.##}元 · 待处理{data.Numbers.ExcludedMessages}条";}else PasteGroupSummary.Text="先填写当前核对的群，再粘贴下注内容。";
 }
 private void SavedPasteGroupChanged(object sender,SelectionChangedEventArgs e)
 {if(SavedPasteGroups.SelectedItem is string group)InputGroup.Text=group;}
 private void PreviewPasteInput()
 {
  var draft=Service.PreviewPaste(InputText.Text,InputGroup.Text,InputMode.SelectedIndex==1);
  DisplayBatch(draft.Rows);_pasteDraft=draft;
  decimal sum=draft.Rows.Where(x=>x.Result.IsRecognized).Sum(x=>x.Result.Items.Sum(i=>i.Amount));
  PreviewCategory.Text=$"本次可计入 {sum:0.##} 元";
  PreviewEvidence.Text=$"当前群：{draft.Group} · {draft.Rows.Count}条 · 待处理{draft.Rows.Count(x=>!x.Result.IsRecognized)}条。尚未入账。";
  PreviewWarnings.Text=Service.PreviouslyPasted(draft)?"本群已有相同原文；确认时会询问是否作为新增下注追加。":"重复号码和重复行按实际次数累计；不明确的记录保存为待处理。";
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
    var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="本群已有相同下注内容",Content="如果是客户再次下单，请选择追加；如果是误重复粘贴，请取消。",PrimaryButtonText="作为新下注追加",CloseButtonText="取消"};
    if(await DialogPresentation.ShowAsync(dialog)!=ContentDialogResult.Primary)return;
   }
   if(!ReferenceEquals(draft,_pasteDraft)||_previewContext!=InputContext)throw new InvalidOperationException("群或内容已变化，请重新预览。");
   var results=Service.CommitPaste(draft);_pasteDraft=null;_lastSavedId=results.Last().Message.Id;
   UpdateCounts();SavedPasteGroups.ItemsSource=Store.ManualGroups();RefreshOverviewConversations();
   var filter=new OverviewFilter(OverviewTime.Day(OverviewTime.LocalNow.Date),"今天",ConversationFilter.ExactName(draft.Group));
   var group=Store.GetOverviewWorkspace(filter);
   PasteGroupSummary.Text=$"{draft.Group} · 今日已计入{group.Numbers.IncludedMessages}条 · {group.Numbers.CombinedAmount:0.##}元 · 待处理{group.Numbers.ExcludedMessages}条";
   Show($"已保存到「{draft.Group}」：新增{results.Count(x=>!x.Duplicate)}条。原文及未识别内容均保存在本机。");
   OverviewGroupBox.Text=ConversationFilter.ExactName(draft.Group);RefreshOverviewConversations();
  }
  catch(Exception ex)when(ex is ArgumentException or InvalidOperationException){Show(ex.Message,true);}
  finally{_pasteSaving=false;}
 }
 private void PasteGroupOverviewClick(object sender,RoutedEventArgs e)
 {
  if(string.IsNullOrWhiteSpace(InputGroup.Text)){Show("请先选择当前群。",true);return;}
  OverviewGroupBox.Text=ConversationFilter.ExactName(InputGroup.Text.Trim());RefreshOverviewConversations();_overviewMarket="";_overviewPlay="";ClassificationSegments();SelectPage("overview");
 }
 internal async Task<object> RunPasteWorkflowSmokeAsync(string directory)
 {
  if(!_manualEntry||captureEnabled)throw new InvalidOperationException("Manual-only test required");
  await Task.Delay(400);
  InputGroup.Text="核对A（合成）";await Task.Delay(100);InputText.Text="08.16个15米\n44各5米，44=30米\n未知下注";PreviewPasteInput();
  if(_pasteDraft is null||Store.Stats().Total!=0||!PreviewCategory.Text.Contains("65"))throw new Exception("Preview mismatch or preview wrote data");
  await CommitPasteInputAsync();
  if(Store.Stats().Total!=3||_pasteDraft!=null)throw new Exception("Commit failed");
  await CommitPasteInputAsync();if(Store.Stats().Total!=3)throw new Exception("Double-click duplicate");
  InputGroup.Text="核对A2（合成）";await Task.Delay(100);if(InputText.Text.Length!=0)throw new Exception("Stale group draft");
  InputText.Text="08各100";PreviewPasteInput();await CommitPasteInputAsync();
  var a=Store.GetOverviewWorkspace(new(null,"A",ConversationFilter.ExactName("核对A（合成）")));
  if(a.Numbers.CombinedAmount!=65||a.Numbers.IncludedMessages!=2||a.Numbers.ExcludedMessages!=1)throw new Exception("Groups mixed");
  InputGroup.Text="核对A（合成）";await Task.Delay(100);InputText.Text="08各10";PreviewPasteInput();
  await CaptureRootAsync(directory,"paste-entry.png");
  PasteGroupOverviewClick(this,new());await Task.Delay(350);await CaptureRootAsync(directory,"paste-group-overview.png");
  SelectPage("messages");RefreshMessages();await Task.Delay(250);await CaptureRootAsync(directory,"paste-records.png");
  return new{Success=true,SyntheticOnly=true,NoWeChat=true,PreviewReadOnly=true,DoubleClickIdempotent=true,GroupSwitchClearsDraft=true,ExactGroupIsolation=true,Saved=4,GroupAAmount=65};
 }
}
