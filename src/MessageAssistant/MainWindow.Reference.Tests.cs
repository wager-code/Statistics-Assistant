using MessageAssistant.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace MessageAssistant;
public sealed partial class MainWindow
{
 // Explicit, fresh synthetic workspace only. No account routing, receiver or OS notifications.
 private static FrameworkElement DialogSurface(DependencyObject parent)
 {
  FrameworkElement? found=null;FrameworkElement? surface=null;double area=0;
  void Find(DependencyObject node){if(node is FrameworkElement f && f.Name is "BackgroundElement" or "ContentDialogBorder" or "DialogSpace")found=f;
   if(node is Border b && b.Background is Microsoft.UI.Xaml.Media.SolidColorBrush brush && brush.Color.A>0 && b.ActualWidth is >=500 and <=780 && b.ActualHeight>=200 && b.ActualWidth*b.ActualHeight>area){surface=b;area=b.ActualWidth*b.ActualHeight;}
   for(int i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node);i++)Find(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node,i));}
  Find(parent);return surface??found??(FrameworkElement)parent;
 }
 internal static FrameworkElement? FindVisualName(DependencyObject root,string name)
 {
  if(root is FrameworkElement f&&f.Name==name)return f;
  for(int i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);i++)if(FindVisualName(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root,i),name) is {} found)return found;
  return null;
 }
 internal static void AssertTabVisuals(params Microsoft.UI.Xaml.Controls.Primitives.ToggleButton[] tabs)
 {
  if(tabs.Count(x=>x.IsChecked==true)!=1)throw new InvalidOperationException("Tab selection is not exclusive");
  foreach(var tab in tabs)if(FindVisualName(tab,"TabRoot") is not Border b||b.BorderThickness.Bottom!=(tab.IsChecked==true?2:0))throw new InvalidOperationException("Stale selected tab visual");
 }
 public async Task<object> RunReferenceUiSmokeAsync(string directory)
 {
  if(!Root.IsLoaded){var ready=new TaskCompletionSource();RoutedEventHandler? handler=null;handler=(_,_)=>{Root.Loaded-=handler;ready.TrySetResult();};Root.Loaded+=handler;await ready.Task;}
  if(captureEnabled||Store.Stats().Total!=0||Store.MonitorTargets().Length!=0)throw new InvalidOperationException("Fresh synthetic reference workspace required");
  long expected=0;var shots=new List<string>();var layouts=new List<object>();object? messageGeometry=null;
  async Task Size(int w,int h){double dpi=Root.XamlRoot.RasterizationScale;AppWindow.Resize(new(AppWindow.Size.Width+(int)Math.Round((w-Root.ActualWidth)*dpi),AppWindow.Size.Height+(int)Math.Round((h-Root.ActualHeight)*dpi)));await Task.Delay(220);ApplyAdaptiveLayout();Root.UpdateLayout();}
  async Task Frame(string name,int width,int height)
  {
   await Size(width,height);
   if(SidebarBrand.Visibility!=Visibility.Visible||SidebarBrand.ActualWidth<=0||SidebarBrand.ActualHeight<=0)throw new InvalidOperationException("Missing brand header: "+name);
   var bounds=PageTitle.TransformToVisual(Root).TransformBounds(new Windows.Foundation.Rect(0,0,PageTitle.ActualWidth,PageTitle.ActualHeight));
   if(Math.Abs(bounds.Width-PageTitle.ActualWidth)>0.1||Math.Abs(bounds.Height-PageTitle.ActualHeight)>0.1||Math.Abs(ShellLayout.ActualWidth-Root.ActualWidth)>0.1)throw new InvalidOperationException("Unexpected whole-window scaling: "+name);
   if(PageTitle.FontSize!=26||ShellLayout.ColumnDefinitions[0].ActualWidth!=200||CompactReceptionText.FontSize!=13)throw new InvalidOperationException("Inconsistent shell typography or navigation width");
   if(IsMessagePage)AssertTabVisuals(AllMessagesTab,RecognizedMessagesTab,UnknownMessagesTab);
   if(_page=="parser")ParserPage.AssertPreviewTabs();
   if(_page=="alerts")AlertPage.AssertTimeFieldsVisible();
   layouts.Add(new{Name=name,WidthDip=Root.ActualWidth,HeightDip=Root.ActualHeight,DpiScale=Root.XamlRoot.RasterizationScale,TitleFontDip=PageTitle.FontSize,BrandVisible=true,ExtraZoom=1});
   await CaptureRootAsync(directory,name+".png");shots.Add(name);
  }
  async Task Shot(string name){await Frame(name,1280,800);await Frame(name+"-compact",1040,800);await Frame(name+"-wide",1600,900);await Size(1280,800);}
  async Task Dialog(Action trigger,string name)
  {
   var captured=new TaskCompletionSource();
   DialogPresentation.Capture=async dialog=>{try{await CaptureElementAsync(DialogSurface(dialog),directory,name+".png");shots.Add(name);captured.TrySetResult();}catch(Exception ex){captured.TrySetException(ex);throw;}};
   try{trigger();await captured.Task.WaitAsync(TimeSpan.FromSeconds(8));await Task.Delay(180);}finally{DialogPresentation.Capture=null;}
   if(Store.Stats().Total!=expected)throw new InvalidOperationException("Cancelled dialog changed messages: "+name);
  }
  int groupIndex=0;foreach(var name in new[]{"测试群（合成）","工作群A（合成）"})Store.SaveMonitor(new(ConversationKind.Group,$"synthetic-reference-{++groupIndex}@chatroom",name,Source:"Synthetic"),null);
  Store.SaveMonitor(new(ConversationKind.Direct,"wxid_synthetic_contact","合成联系人",Source:"Synthetic"),null);
  var records=new[]{"新澳特码17各500米","门特码49各20米","新奥特码07.19各20米","01.02各10米","测试普通消息","01.02各"}.Select(x=>Service.Submit(x,"测试群（合成）",MessageOrigin.Synthetic)).ToArray();
  expected=Store.Stats().Total;Notice.IsOpen=false;
  SelectPage("overview");OverviewDemoBox.IsChecked=true;await RefreshOverviewAsync();await Size(1056,784);await Shot("01-overview");
  if(_numberBoardSnapshot?.NumberAmount!=580)throw new InvalidOperationException("Reference fixture total mismatch");
  await Dialog(()=>DateRangeClick(OverviewDateButton,new()),"A-date-range");
  await Dialog(()=>AmountReportClick(this,new()),"D-export");
  await Dialog(()=>_=DeleteBoardRowsAsync(_numberBoardSnapshot!.Keys,"删除所选消息？"),"H-delete");
  SelectPage("messages");await Size(1588,934);RefreshMessages(records[2].Message.Id);Root.UpdateLayout();await Shot("03-messages");
  var editBounds=EditSelectedButton.TransformToVisual(Root).TransformBounds(new Windows.Foundation.Rect(0,0,EditSelectedButton.ActualWidth,EditSelectedButton.ActualHeight));if(editBounds.Bottom>Root.ActualHeight-20)throw new InvalidOperationException("Short message edit button clipped at reference size");
  await Size(1568,904);await CaptureElementAsync(MainContentRegion,directory,"03-message-content-reference.png");shots.Add("03-message-content-reference");
  var tableBounds=MessageTablePanel.TransformToVisual(MainContentRegion).TransformBounds(new Windows.Foundation.Rect(0,0,MessageTablePanel.ActualWidth,MessageTablePanel.ActualHeight));
  var detailBounds=DetailCard.TransformToVisual(MainContentRegion).TransformBounds(new Windows.Foundation.Rect(0,0,DetailCard.ActualWidth,DetailCard.ActualHeight));
  if(Math.Abs(tableBounds.X-16)>2||tableBounds.Y>205||detailBounds.Width is <279 or >381||Math.Abs(detailBounds.X-tableBounds.Right-12)>2||Math.Abs(detailBounds.Right-(MainContentRegion.ActualWidth-16))>2||SearchBox.FontSize!=14||ReviewMarketBox.FontSize!=14)throw new InvalidOperationException("Compact message panel geometry or typography drifted");
  messageGeometry=new{ContentWidth=MainContentRegion.ActualWidth,ContentHeight=MainContentRegion.ActualHeight,Table=new{tableBounds.X,tableBounds.Y,tableBounds.Width,tableBounds.Height},Details=new{detailBounds.X,detailBounds.Y,detailBounds.Width,detailBounds.Height}};
  ReviewDetailsExpander.IsExpanded=true;await Task.Delay(60);if(FindVisualName(ReviewDetailsExpander,"ExpanderContent") is not {} content||content.Visibility!=Visibility.Visible)throw new InvalidOperationException("History did not expand");ReviewDetailsExpander.IsExpanded=false;
  await Size(1280,800);
  await Frame("03-messages-1200",1200,800);await Size(1280,800);
  await Dialog(()=>EditResultDialogClick(this,new()),"B-correction");
  SelectPage("unknown");await Shot("06-pending-messages");
  SelectPage("monitors");MonitorPage.Configure(Store);await Size(1584,945);await Shot("04-monitor-groups");
  MonitorPage.ShowPrivatePreview();await Shot("05-monitor-contacts");
  await Dialog(()=>MonitorPage.PreviewAddContactDialog(),"E-add-contact");
  SelectPage("parser");await Size(1056,650);var parser=ParserPage.RunSmoke();await Shot("02-parser-aliases");
  await Dialog(()=>_=ParserPage.PreviewAliasDialogAsync(),"C-alias");
  Task<object>? parserComparison=null;await Dialog(()=>parserComparison=ParserPage.RunComparisonSmokeAsync(),"I-rule-comparison");var parserComparisonResult=await parserComparison!;
  ParserPage.SelectPreviewTab(1);await Shot("09-parser-units");ParserPage.SelectPreviewTab(2);await Shot("08-parser-formats");
  SelectPage("data");await Size(1056,784);await Shot("07-local-data");
  string backup=Path.Combine(directory,"synthetic-reference-backup.db");Store.Backup(backup);
  await Dialog(()=>_=ConfirmRestoreAsync(backup),"G-restore-backup");
  await LoadImportPreviewAsync(".txt",System.Text.Encoding.UTF8.GetBytes("新澳特码07.19各20米\n测试普通消息"));
  await Dialog(()=>_=ShowImportDialogAsync("synthetic-preview.txt"),"F-import-preview");
  SelectPage("alerts");await Shot("10-alerts-startup");
  var clients=new MessageAssistant.Receiving.WeChatClientSelection(new SyntheticClientCatalog());await clients.RefreshAsync();clients.Select(clients.Clients[0].Process);RenderAccountChoices(clients);SelectPage("accounts");await Shot("15-wechat-accounts");
  SelectPage("input");await Shot("11-manual-input");
  SelectPage("rules");await Shot("12-keyword-rules");
  SelectPage("audit");await Shot("13-audit-records");
  SelectPage("receive");await ReceivePage.RunSyntheticSmokeAsync();await Shot("14-receive-diagnostics");ReceivePage.Shutdown();
  if(Store.Stats().Total!=expected)throw new InvalidOperationException("Preview unexpectedly changed messages");
  var pagination=await RunNumberedPaginationSmokeAsync();
  await Size(1200,800);var scrolling=await RunMessageScrollSmokeAsync();await CaptureRootAsync(directory,"03-message-scrollbar.png");shots.Add("03-message-scrollbar");
  var defaultPlain=await RunDefaultPlainOverviewSmokeAsync();await CaptureRootAsync(directory,"01-overview-default-plain-60.png");shots.Add("01-overview-default-plain-60");
  return new{Success=true,SyntheticOnly=true,LiveReceiverEnabled=false,UserDatabaseTouched=false,TypographyMode="NativeDIP",BrandVisibleOnEveryPage=true,ExtraWindowZoomRemoved=true,Layouts=layouts,MessageGeometry=messageGeometry,ScreenshotMessages=expected,FinalFixtureMessages=Store.Stats().Total,Pagination=pagination,MessageScrolling=scrolling,DefaultPlainOverview=defaultPlain,Parser=parser,ParserComparison=parserComparisonResult,Screenshots=shots,NotRealWeChatAcceptance=true};
 }
 private async Task<object> RunNumberedPaginationSmokeAsync()
 {
  for(int i=1;i<=49;i++)Service.Submit(i==49?"49各\n1":$"{i:00}/1","分页验收（合成）",MessageOrigin.Synthetic);
  _selectedId=null;messagePage=0;SelectPage("messages");RefreshMessages();Root.UpdateLayout();
  var first=((IEnumerable<MessageRecord>)MessageList.ItemsSource).Select(x=>x.Id).ToHashSet();
  if(first.Count!=50||MessagePageButtons.Children.Count!=2)throw new InvalidOperationException("Numbered pagination first page mismatch");
  var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer((Button)MessagePageButtons.Children[1]);
  ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();await Task.Delay(150);
  var second=((IEnumerable<MessageRecord>)MessageList.ItemsSource).Select(x=>x.Id).ToArray();
  if(messagePage!=1||second.Length!=5||second.Any(first.Contains))throw new InvalidOperationException("Numbered pagination button did not select the second page");
  return new{Rows=55,FirstPage=50,SecondPage=second.Length,Distinct=true};
 }
 private async Task<object> RunMessageScrollSmokeAsync()
 {
  messagePage=0;BindMessagePage(null);Root.UpdateLayout();await Task.Delay(150);MessageListLoaded(MessageList,new());SyncMessageScroll();
  if(messageScrollViewer is not {} viewer||viewer.ScrollableHeight<=0||!MessageVerticalScrollBar.IsEnabled||MessageVerticalScrollBar.ActualWidth<12)throw new InvalidOperationException("Persistent scrollbar was not attached to overflowing messages");
  var first=((IEnumerable<MessageRecord>)MessageList.ItemsSource).First();var container=MessageList.ContainerFromIndex(0) as FrameworkElement??throw new InvalidOperationException("Multiline fixture row not realized");
  var preview=FindVisualName(container,"MessagePreviewText") as TextBlock;
  if(!first.RawText.Contains('\n')||preview is null||preview.Text.Contains('\n')||preview.MaxLines!=1)throw new InvalidOperationException("Compact row lost raw multiline text or rendered several lines");
  double headerY=MessageTableHeaderHost.TransformToVisual(Root).TransformPoint(new(0,0)).Y,target=viewer.ScrollableHeight/2;
  var peer=new Microsoft.UI.Xaml.Automation.Peers.ScrollBarAutomationPeer(MessageVerticalScrollBar);
  var range=(Microsoft.UI.Xaml.Automation.Provider.IRangeValueProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.RangeValue);
  // Materializing virtual rows can refine the extent. As a thumb drag does,
  // update the requested position against that live range until it settles.
  for(int attempt=0;attempt<4;attempt++){target=viewer.ScrollableHeight/2;range.SetValue(target);await Task.Delay(120);if(Math.Abs(viewer.VerticalOffset-target)<=2)break;}
  if(Math.Abs(viewer.VerticalOffset-target)>2||Math.Abs(MessageTableHeaderHost.TransformToVisual(Root).TransformPoint(new(0,0)).Y-headerY)>1)throw new InvalidOperationException($"Native scroll mismatch: target {target}, offset {viewer.VerticalOffset}, bar {MessageVerticalScrollBar.Value}, max {viewer.ScrollableHeight}, header {headerY}/{MessageTableHeaderHost.TransformToVisual(Root).TransformPoint(new(0,0)).Y}");
  viewer.ChangeView(null,viewer.ScrollableHeight,null,true);await Task.Delay(100);if(Math.Abs(MessageVerticalScrollBar.Value-viewer.VerticalOffset)>2)throw new InvalidOperationException("Content scrolling did not synchronize the scrollbar");
  range.SetValue(0);await Task.Delay(100);
  return new{NativeRangeInteraction=true,BidirectionalSynchronization=true,PinnedHeader=true,SingleLinePreviewPreservesRaw=true,TrackWidthDip=MessageVerticalScrollBar.ActualWidth,ActualMouseDragTested=false};
 }
 private async Task<object> RunDefaultPlainOverviewSmokeAsync()
 {
  const string group="旧记录默认平码（合成）";var ids=new List<string>();
  foreach(string text in new[]{"49/20","17 19各20米"}){
   string id=Guid.NewGuid().ToString("N");ids.Add(id);var result=NumberAmountParser.Parse(text) with{SourceLabel="澳门|未注明"};Store.Add(new(id,TextIdentity.Fingerprint(group,text,MessageOrigin.Synthetic),group,text,MessageOrigin.Synthetic,DateTimeOffset.Now,result,result));
  }
  SelectPage("overview");OverviewDemoBox.IsChecked=true;OverviewGroupBox.Text=group;
  syncingConversations=true;try{OverviewConversationBox.ItemsSource=new[]{new ConversationChoice(group,group)};OverviewConversationBox.SelectedIndex=0;}finally{syncingConversations=false;}
  _overviewMarket="澳门";_overviewPlay="平码";ClassificationSegments();await RefreshOverviewAsync();Root.UpdateLayout();
  if(OverviewMoney.Text!="60元"||OverviewIncluded.Text!="2条"||_numberBoardSnapshot?.Numbers[16].Amount!=20||_numberBoardSnapshot.Numbers[18].Amount!=20||_numberBoardSnapshot.Numbers[48].Amount!=20||PlayPlain.IsChecked!=true)throw new InvalidOperationException("Actual Macau/plain overview did not show legacy 60-yuan records");
  if(ids.Any(id=>Store.Find(id)!.Current.SourceLabel!="澳门|未注明"||Store.Find(id)!.Revision!=0))throw new InvalidOperationException("Default play projection rewrote legacy payloads");
  return new{Amount=60,Messages=2,LegacyLabelsUntouched=true,MacauPlainSelected=true};
 }
}
