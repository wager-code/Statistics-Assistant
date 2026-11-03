using MessageAssistant.Core;
using MessageAssistant.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
namespace MessageAssistant;
public sealed partial class MainWindow
{
 private Grid? _manualDashboard;
 private Microsoft.UI.Xaml.Controls.Primitives.ToggleButton? _allPlayButton;
 private ManualSession? _manualSession;
 private bool _syncingSessions;
 private ListView _sessionList=new(){DisplayMemberPath="Name",SelectionMode=ListViewSelectionMode.Single,MaxHeight=210,HorizontalContentAlignment=HorizontalAlignment.Stretch};
 private TextBox _sessionSearch=new(){PlaceholderText="查找会话",MinHeight=32,FontSize=13};
 private TextBlock _sessionHeading=new(){FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis};
 private Button _pastePreviewButton=new(){Content="识别预览"},_pasteCommitButton=new(){Content="确认入账"},_renameSessionButton=new(){Content="改名",MinHeight=32,Padding=new Thickness(8,3,8,3)};
 private string SessionScope=>_manualSession?.Scope??ConversationFilter.Session(new string('0',32));
 private T Detach<T>(T element) where T:FrameworkElement
 {if(ReferenceEquals(element,InputMode)){InputContextGrid.Children.Remove(element);return element;}
  if(ReferenceEquals(element,InputText)){InputContentStack.Children.Remove(element);return element;}
  if(ReferenceEquals(element,PreviewCategory)||ReferenceEquals(element,PreviewEvidence)||ReferenceEquals(element,PreviewWarnings)||ReferenceEquals(element,BatchResultList)){PreviewContentStack.Children.Remove(element);return element;}
  switch(element.Parent){case Panel p:p.Children.Remove(element);break;case Border b:b.Child=null;break;case ContentControl c:c.Content=null;break;}return element;}
 private static Border DashboardCard(UIElement content,Thickness? padding=null)=>new(){Child=content,Background=new SolidColorBrush(Microsoft.UI.Colors.White),BorderBrush=new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255,213,221,227)),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),Padding=padding??new Thickness(12)};
 internal async Task InitializeManualDashboardAsync()
 {
  if(!Root.IsLoaded){var ready=new TaskCompletionSource();RoutedEventHandler? loaded=null;loaded=(_,_)=>{Root.Loaded-=loaded;ready.TrySetResult();};Root.Loaded+=loaded;await ready.Task;}
  if(_manualDashboard is null)BuildManualDashboard();SelectPage("overview");
 }
 private void BuildManualDashboard()
 {
  var parent=(Panel)OverviewPage.Parent;
  _manualDashboard=new Grid{ColumnSpacing=12};_manualDashboard.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});_manualDashboard.ColumnDefinitions.Add(new(){Width=new GridLength(236)});Grid.SetRow(_manualDashboard,2);
  var center=new Grid{RowSpacing=10};center.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});center.RowDefinitions.Add(new(){Height=GridLength.Auto});
  parent.Children.Remove(OverviewPage);Grid.SetRow(OverviewPage,0);center.Children.Add(OverviewPage);
  // Move the actual native controls rather than duplicate an input/preview path.
  var composer=new Grid{RowSpacing=8,ColumnSpacing=8};composer.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});composer.ColumnDefinitions.Add(new(){Width=new GridLength(180)});for(int i=0;i<3;i++)composer.RowDefinitions.Add(new(){Height=GridLength.Auto});
  composer.Children.Add(_sessionHeading);Detach(InputMode);InputMode.Header=null;InputMode.MinHeight=32;InputMode.FontSize=13;Grid.SetColumn(InputMode,1);composer.Children.Add(InputMode);
  Detach(InputText);InputText.Height=90;InputText.Padding=new Thickness(10,7,10,7);Grid.SetRow(InputText,1);Grid.SetColumnSpan(InputText,2);composer.Children.Add(InputText);
  var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};_pastePreviewButton.Click+=PreviewClick;_pasteCommitButton.Click+=SubmitClick;_pastePreviewButton.Background=new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255,23,132,98));_pastePreviewButton.Foreground=new SolidColorBrush(Microsoft.UI.Colors.White);actions.Children.Add(_pastePreviewButton);actions.Children.Add(_pasteCommitButton);Grid.SetRow(actions,2);Grid.SetColumnSpan(actions,2);composer.Children.Add(actions);
  var composerCard=DashboardCard(composer);Grid.SetRow(composerCard,1);center.Children.Add(composerCard);_manualDashboard.Children.Add(center);
  var sidebar=new Grid{RowSpacing=10};sidebar.RowDefinitions.Add(new(){Height=GridLength.Auto});sidebar.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
  var sessions=new StackPanel{Spacing=8};var title=new Grid();title.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});title.ColumnDefinitions.Add(new(){Width=GridLength.Auto});title.Children.Add(new TextBlock{Text="我的会话",FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
  var add=new Button{Content="＋ 新建",MinHeight=32,Padding=new Thickness(8,3,8,3)};add.Click+=async(_,_)=>await EditManualSessionAsync(false);Grid.SetColumn(add,1);title.Children.Add(add);sessions.Children.Add(title);sessions.Children.Add(_sessionSearch);sessions.Children.Add(_sessionList);_renameSessionButton.Click+=async(_,_)=>await EditManualSessionAsync(true);sessions.Children.Add(_renameSessionButton);sidebar.Children.Add(DashboardCard(sessions));
  var preview=new StackPanel{Spacing=8};preview.Children.Add(new TextBlock{Text="本次核对",FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});Detach(PreviewCategory);PreviewCategory.FontSize=18;preview.Children.Add(PreviewCategory);preview.Children.Add(Detach(PreviewEvidence));preview.Children.Add(Detach(PreviewWarnings));preview.Children.Add(Detach(BatchResultList));
  var previewScroll=new ScrollViewer{Content=preview,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};var previewCard=DashboardCard(previewScroll);Grid.SetRow(previewCard,1);sidebar.Children.Add(previewCard);Grid.SetColumn(sidebar,1);_manualDashboard.Children.Add(sidebar);parent.Children.Add(_manualDashboard);
  OverviewConversationBox.Visibility=Visibility.Collapsed;var filters=(Grid)OverviewConversationBox.Parent;filters.ColumnDefinitions[1].Width=new GridLength(1,GridUnitType.Star);filters.ColumnDefinitions[2].Width=new GridLength(0);filters.ColumnDefinitions[3].Width=new GridLength(128);AmountExportButton.Width=128;
  foreach(var b in new[]{MarketMacau,MarketNewMacau,MarketPending}){b.MinWidth=64;b.Padding=new Thickness(8,3,8,3);}var playTabs=(StackPanel)PlaySpecial.Parent;playTabs.Visibility=Visibility.Visible;
  _allPlayButton=new(){Content="全部玩法",Tag="",Style=PlaySpecial.Style,MinHeight=28,MinWidth=86,Padding=new Thickness(12,3,12,3)};_allPlayButton.Click+=PlayClick;playTabs.Children.Insert(0,_allPlayButton);
  // Detailed records stay in their existing page; keep the numbers visible above the pinned input.
  if(OverviewRecentList.Parent is FrameworkElement recent&&recent.Parent is FrameworkElement card)card.Visibility=Visibility.Collapsed;
  _sessionList.SelectionChanged+=(_,_)=>{if(!_syncingSessions&&_sessionList.SelectedItem is ManualSession s)SelectManualSession(s);};
  _sessionSearch.TextChanged+=(_,_)=>RefreshManualSessions();
  RefreshManualSessions();var all=Store.ManualSessions();var active=all.FirstOrDefault(x=>x.Id==Store.ActiveManualSession())??all.FirstOrDefault();SelectManualSession(active);
 }
 private void RefreshManualSessions()
 {
  if(_manualDashboard is null)return;_syncingSessions=true;
  try{var rows=Store.ManualSessions().Where(x=>x.Name.Contains(_sessionSearch.Text,StringComparison.OrdinalIgnoreCase)).ToArray();_sessionList.ItemsSource=rows;_sessionList.SelectedItem=rows.FirstOrDefault(x=>x.Id==_manualSession?.Id);}
  finally{_syncingSessions=false;}
 }
 private void SelectManualSession(ManualSession? session)
 {
  _manualSession=session;_manualGroup=session?.Name??"";_pasteDraft=null;_previewContext=null;InputText.Text="";InputGroup.Text=_manualGroup;
  Notice.IsOpen=false;_sessionHeading.Text=session is null?"先在右侧新建会话":session.Name+" · 粘贴录入";
  InputText.IsEnabled=_pastePreviewButton.IsEnabled=_pasteCommitButton.IsEnabled=_renameSessionButton.IsEnabled=session!=null;
  if(session!=null)Store.SaveActiveManualSession(session.Id);
  PreviewCategory.Text="等待粘贴";PreviewEvidence.Text=session is null?"新建会话并自定义名称，再登记下注内容。":"当前会话："+session.Name;PreviewWarnings.Text="";BatchResultList.ItemsSource=null;BatchResultList.Visibility=Visibility.Collapsed;
  _overviewMarket=_overviewPlay="";ClassificationSegments();OverviewGroupBox.Text=SessionScope;RefreshOverviewConversations();RefreshManualSessions();if(_page=="overview")_=RefreshOverviewAsync();
 }
 private async Task EditManualSessionAsync(bool rename)
 {
  var before=rename?_manualSession:null;if(rename&&before is null)return;
  var input=new TextBox{Header="会话名称",PlaceholderText="例如：工作群A、代理张先生",MaxLength=80,Text=before?.Name??""};var error=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=new SolidColorBrush(Microsoft.UI.Colors.DarkRed)};
  var content=new StackPanel{Spacing=10,Children={input,new TextBlock{Text="会话分别登记和统计；重命名保留原文及原登记名称。",TextWrapping=TextWrapping.Wrap,FontSize=12},error}};
  ManualSession? saved=null;var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title=rename?"重命名会话":"新建会话",Content=content,PrimaryButtonText=rename?"保存名称":"创建会话",CloseButtonText="取消"};
  dialog.PrimaryButtonClick+=(_,args)=>{try{saved=Store.SaveManualSession(before?.Id,input.Text,before?.Name);}catch(Exception ex)when(ex is ArgumentException or InvalidOperationException){error.Text=ex.Message;args.Cancel=true;}};
  if(await DialogPresentation.ShowAsync(dialog)==ContentDialogResult.Primary&&saved!=null)SelectManualSession(saved);
 }
}
