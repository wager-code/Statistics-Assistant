using MessageAssistant.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
namespace MessageAssistant;
public sealed partial class MainWindow
{
 private int messagePage;
 private const int MessagePageSize=50;
 private void MessageTableRowDataChanged(FrameworkElement sender,DataContextChangedEventArgs e){if(sender is Grid grid)UpdateMessageRowMetrics(grid);}
 private void MessageTableRowSizeChanged(object sender,SizeChangedEventArgs e)
 {
  if(sender is not Grid grid)return;
  UpdateMessageRowMetrics(grid);
 }
 private static void UpdateMessageRowMetrics(Grid grid)
 {
  double horizontal=grid.ActualWidth<520?8:10;
  foreach(var cell in grid.Children.OfType<Border>())cell.Padding=new Thickness(horizontal,8,horizontal,8);
  if(grid.DataContext is MessageRecord)grid.MinHeight=46;
 }
 private bool syncingMessageControls;
 private readonly DispatcherTimer messageFilterTimer=new(){Interval=TimeSpan.FromMilliseconds(250)};
 private void MessageFilterChanged(object sender,TextChangedEventArgs e)
 {
  if(!_initialized||!IsMessagePage||syncingMessageControls)return;
  messageFilterTimer.Stop();messageFilterTimer.Tick-=MessageFilterTick;messageFilterTimer.Tick+=MessageFilterTick;messageFilterTimer.Start();
 }
 private void MessageFilterTick(object? sender,object e){messageFilterTimer.Stop();messagePage=0;Run(()=>RefreshMessages());}
 private void ReviewClassificationChanged(object sender,SelectionChangedEventArgs e){if(!_initialized||syncingMessageControls)return;_reviewMarket=(ReviewMarketBox.SelectedItem as ComboBoxItem)?.Tag?.ToString()??"";messagePage=0;Run(()=>RefreshMessages());}
 private void ReviewPlayChanged(object sender,SelectionChangedEventArgs e){if(!_initialized||syncingMessageControls)return;_reviewPlay=(ReviewPlayBox.SelectedItem as ComboBoxItem)?.Tag?.ToString()??"";messagePage=0;Run(()=>RefreshMessages());}
 private void ReviewConversationChanged(object sender,SelectionChangedEventArgs e){if(!_initialized||syncingMessageControls||ReviewConversationBox.SelectedItem is not ConversationChoice item)return;GroupSearchBox.Text=item.Id;messagePage=0;Run(()=>RefreshMessages());}
 private OverviewFilter MessageFilter()=>new(_reviewWindow,_reviewScopeName??"全部时间",GroupSearchBox.Text.Trim(),_reviewIncludeSynthetic,SearchBox.Text.Trim(),_reviewMarket,_reviewPlay);
 private void SyncMessageControls(IReadOnlyList<MessageRecord> rows)
 {
  syncingMessageControls=true;
  try{
   ReviewMarketBox.SelectedItem=ReviewMarketBox.Items.OfType<ComboBoxItem>().First(x=>(x.Tag?.ToString()??"")==_reviewMarket);
   ReviewPlayBox.SelectedItem=ReviewPlayBox.Items.OfType<ComboBoxItem>().FirstOrDefault(x=>(x.Tag?.ToString()??"")==_reviewPlay)??ReviewPlayBox.Items[0];
   var choices=new[]{new ConversationChoice("全部会话","")}.Concat(_manualEntry?Store.ManualSessions().Select(x=>new ConversationChoice(x.Name,x.Scope)):Store.MonitorTargets().Select(x=>new ConversationChoice(x.Heading,x.TargetId))).ToList();
   if(GroupSearchBox.Text.Length>0&&choices.All(x=>x.Id!=GroupSearchBox.Text))choices.Add(new(GroupSearchBox.Text,GroupSearchBox.Text));
   ReviewConversationBox.ItemsSource=choices;ReviewConversationBox.SelectedItem=choices.FirstOrDefault(x=>x.Id==GroupSearchBox.Text)??choices[0];
   ReviewDateLabel.Text=_reviewScopeName??"全部时间";AllMessagesTab.Content=$"全部  {rows.Count}";RecognizedMessagesTab.Content=$"已识别  {rows.Count(x=>x.IsRecognized)}";UnknownMessagesTab.Content=$"待处理  {rows.Count(x=>!x.IsRecognized)}";
  }finally{syncingMessageControls=false;}
 }
 private void BindMessagePage(string? preferred)
 {
  int selected=preferred is null?-1:_shown.ToList().FindIndex(x=>x.Id==preferred);
  if(selected>=0)messagePage=selected/MessagePageSize;
  messagePage=Math.Clamp(messagePage,0,Math.Max(0,(_shown.Count-1)/MessagePageSize));
  var page=_shown.Skip(messagePage*MessagePageSize).Take(MessagePageSize).ToArray();MessageList.ItemsSource=page;
  ListCaption.Text=$"共{_shown.Count}条";MessagePageText.Text=$"{messagePage+1} / {Math.Max(1,(_shown.Count+MessagePageSize-1)/MessagePageSize)}";
  MessagePreviousButton.IsEnabled=messagePage>0;MessageNextButton.IsEnabled=(messagePage+1)*MessagePageSize<_shown.Count;
  RenderMessagePageButtons();
  MessageList.SelectedItem=page.FirstOrDefault(x=>x.Id==preferred)??page.FirstOrDefault();
  if(page.Length==0)ClearInspector();
 }
 private void MessagePageClick(object sender,RoutedEventArgs e){messagePage+=int.Parse((string)((FrameworkElement)sender).Tag);_selectedId=null;BindMessagePage(null);}
 private void RenderMessagePageButtons()
 {
  MessagePageButtons.Children.Clear();int pages=Math.Max(1,(_shown.Count+MessagePageSize-1)/MessagePageSize);
  for(int index=Math.Max(0,messagePage-1);index<=Math.Min(pages-1,messagePage+1);index++)
  {
   int target=index;var button=new Button{Content=(index+1).ToString(),MinWidth=32,Width=32,MinHeight=32,Padding=new Thickness(4),FontSize=14};
   if(index==messagePage)button.Style=(Style)Application.Current.Resources["AccentButtonStyle"];
   Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,$"第{index+1}页，共{pages}页");
   button.Click+=(_,_)=>{messagePage=target;_selectedId=null;BindMessagePage(null);};MessagePageButtons.Children.Add(button);
  }
 }
 private RecordAuditSnapshot MessageExportSnapshot()
 {
  var snapshot=Store.GetAuditSnapshot(MessageFilter());
  var rows=snapshot.Records.Where(x=>(_page!="recognized"||x.IsRecognized)&&(_page!="unknown"||!x.IsRecognized)&&(!_reviewPendingOnly||x.IsRecognized&&x.ReviewStatus==ReviewStatus.Unreviewed)).ToArray();
  return snapshot with{Filter=snapshot.Filter with{Label=snapshot.Filter.Label+(_page=="recognized"?" / 已识别":_page=="unknown"?" / 待处理":"")},Records=rows,Counts=new(rows.LongLength,rows.LongCount(x=>x.AuditState==RecordAuditState.Pending),rows.LongCount(x=>x.AuditState==RecordAuditState.Reviewed),rows.LongCount(x=>x.AuditState==RecordAuditState.Excluded)),History=rows.ToDictionary(x=>x.Id,x=>snapshot.History[x.Id])};
 }
 private async void ExportViewClick(object sender,RoutedEventArgs e)
 {
  try{var snapshot=MessageExportSnapshot();var format=new ComboBox{Header="文件格式",ItemsSource=new[]{"Excel工作簿（.xlsx）","CSV（.csv）","JSON（.json）"},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};var content=new StackPanel{Spacing=14};content.Children.Add(new TextBlock{Text=$"时间范围　{snapshot.Filter.Label}\n彩种　{(snapshot.Filter.Market.Length==0?"全部":snapshot.Filter.Market)}\n会话　{(snapshot.Filter.Group.Length==0?"全部会话":snapshot.Records.FirstOrDefault()?.GroupName??"所选会话")}\n范围消息　{snapshot.Records.Count}条",TextWrapping=TextWrapping.Wrap});content.Children.Add(format);content.Children.Add(new TextBlock{Text="仅保存到本机，下一步选择文件位置。",TextWrapping=TextWrapping.Wrap});var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="导出记录",Content=content,PrimaryButtonText="选择保存位置",CloseButtonText="取消"};if(await DialogPresentation.ShowAsync(dialog)==ContentDialogResult.Primary)await ExportAuditAsync(snapshot,new[]{".xlsx",".csv",".json"}[format.SelectedIndex]);}catch(Exception ex){Show(ex is ArgumentException or InvalidOperationException?ex.Message:"导出记录未完成。",true);}
 }
 private async void EditResultDialogClick(object sender,RoutedEventArgs e)
 {
  if(_selectedId is null)return;var record=Store.Find(_selectedId);if(record is null)return;
  var market=new ComboBox{Header="彩种",ItemsSource=_manualEntry?(record.ClassificationMarket=="澳门"?new[]{"新澳门","香港","待确认","澳门"}:new[]{"新澳门","香港","待确认"}):new[]{"澳门","新澳门","香港","待确认"},SelectedItem=record.ClassificationMarket,HorizontalAlignment=HorizontalAlignment.Stretch};
  var play=new ComboBox{Header="玩法",ItemsSource=new[]{"特码","平码","平特","尾组","未注明"},SelectedItem=record.ClassificationPlay,HorizontalAlignment=HorizontalAlignment.Stretch};
  var items=new StackPanel{Spacing=8};var editors=new List<(Grid Row,TextBox Number,NumberBox Amount)>();var total=new TextBlock{FontSize=18,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Right};
  void Sum()=>total.Text="合计 "+NumberBoardCsv.Money(editors.Where(x=>double.IsFinite(x.Amount.Value)&&x.Amount.Value>=0&&x.Amount.Value<=(double)NumberAmountParser.MaxAmount).Sum(x=>(decimal)x.Amount.Value))+"元";
  void Add(string number="",decimal amount=0){var n=new TextBox{Text=number,PlaceholderText="号码",MaxLength=2};var a=new NumberBox{Value=(double)amount,Minimum=0,Maximum=(double)NumberAmountParser.MaxAmount,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Hidden};var remove=new Button{Content="删除",Foreground=new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255,0,134,93))};var row=new Grid{ColumnSpacing=10};row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.Children.Add(n);Grid.SetColumn(a,1);row.Children.Add(a);Grid.SetColumn(remove,2);row.Children.Add(remove);editors.Add((row,n,a));items.Children.Add(row);a.ValueChanged+=(_,_)=>Sum();remove.Click+=(_,_)=>{editors.RemoveAll(x=>ReferenceEquals(x.Row,row));items.Children.Remove(row);Sum();};}
  foreach(var item in record.Current.Items)Add(item.Number,item.Amount);if(editors.Count==0)Add();Sum();
  var add=new Button{Content="添加一项",HorizontalAlignment=HorizontalAlignment.Left};add.Click+=(_,_)=>{if(editors.Count<NumberAmountParser.MaxItems)Add();};var note=new TextBox{Header="修改原因（选填）",MaxLength=1000};var error=new TextBlock{TextWrapping=TextWrapping.Wrap};
  var panel=new StackPanel{Spacing=12,MinWidth=500};panel.Children.Add(new TextBox{Header="原始消息",Text=record.RecognitionText,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=120});var choices=new Grid{ColumnSpacing=14};choices.ColumnDefinitions.Add(new());choices.ColumnDefinitions.Add(new());choices.Children.Add(market);Grid.SetColumn(play,1);choices.Children.Add(play);panel.Children.Add(choices);panel.Children.Add(new TextBlock{Text="号码　　　　　　　　　单项金额"});panel.Children.Add(new ScrollViewer{Content=items,MaxHeight=240});panel.Children.Add(add);panel.Children.Add(total);panel.Children.Add(note);panel.Children.Add(new TextBlock{Text="原文保留，修改将记录历史。",FontSize=12});panel.Children.Add(error);
  var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="修改识别结果",Content=panel,PrimaryButtonText="保存修改",CloseButtonText="取消"};MessageRecord? changed=null;
  dialog.PrimaryButtonClick+=(_,args)=>{try{if(editors.Any(x=>!double.IsFinite(x.Amount.Value)||x.Amount.Value<=0||x.Amount.Value>(double)NumberAmountParser.MaxAmount))throw new ArgumentException("请填写有效的单项金额。");var parsed=editors.Select(x=>new NumberAmount(x.Number.Text.Trim().PadLeft(2,'0'),(decimal)x.Amount.Value,play.SelectedItem?.ToString()=="尾组"?TargetKind.TailGroup:TargetKind.Number)).ToArray();if(play.SelectedItem?.ToString()=="尾组")parsed=parsed.Select(x=>x with{Number=x.Number.TrimStart('0') is{Length:>0} s?s:"0"}).ToArray();changed=Service.ReviewStructured(record.Id,record.Revision,market.SelectedItem?.ToString()??"待确认",play.SelectedItem?.ToString()??"未注明",parsed,note.Text);}catch(Exception ex)when(ex is ArgumentException or InvalidOperationException){error.Text=ex.Message;args.Cancel=true;}};
  if(await DialogPresentation.ShowAsync(dialog)==ContentDialogResult.Primary&&changed!=null){NavigateTo(changed);await RefreshOverviewAsync();}
 }
}
