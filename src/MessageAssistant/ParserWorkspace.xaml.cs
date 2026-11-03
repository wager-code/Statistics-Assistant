using MessageAssistant.Core;
using MessageAssistant.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace MessageAssistant;
public sealed partial class ParserWorkspace:UserControl
{
 private ParserConfiguration loaded=ParserConfiguration.Default;private MessageStore? store;private string[] macau=[],newMacau=[];private CancellationTokenSource? comparisonCancellation;
 public ParserWorkspace(){InitializeComponent();Unloaded+=(_,_)=>CancelComparison();}
 public void Configure(MessageStore source){if(store==source)return;CancelComparison();store=source;Reload();}
 internal void Reload(){if(store is null)return;var p=store.ParsingConfiguration();loaded=p;macau=(pastedRules?p.HongKongAliases:p.MacauAliases).ToArray();newMacau=(pastedRules?p.CurrentNewMacauAliases:p.NewMacauAliases).ToArray();EachEnabled.IsChecked=p.Each;SlashEnabled.IsChecked=p.Slash;BuyEnabled.IsChecked=p.Buy;TailEnabled.IsChecked=p.Tails;MiEnabled.IsChecked=p.Mi;ZodiacTableBox.SelectedIndex=p.ZodiacTableVersion=="2026-horse"?1:0;RenderAliases();Status.Text="";}
 private ParserConfiguration Draft()=>loaded with{MacauAliases=pastedRules?loaded.MacauAliases:macau.ToArray(),NewMacauAliases=pastedRules?loaded.NewMacauAliases:newMacau.ToArray(),PastedNewMacauAliases=pastedRules?newMacau.ToArray():loaded.PastedNewMacauAliases,HongKongAliases=pastedRules?macau.ToArray():loaded.HongKongAliases,Each=EachEnabled.IsChecked==true,Slash=SlashEnabled.IsChecked==true,Buy=BuyEnabled.IsChecked==true,Tails=TailEnabled.IsChecked==true,Mi=MiEnabled.IsChecked==true,ZodiacTableVersion=ZodiacTableBox.SelectedIndex==1?"2026-horse":null};
 private void RenderAliases(){NewAliasesText.Text=string.Join("、",newMacau);MacauAliasesText.Text=string.Join("、",macau);NewAliasChips.ItemsSource=newMacau;MacauAliasChips.ItemsSource=macau;}
 private void TabClick(object sender,RoutedEventArgs e){int index=int.Parse((string)((FrameworkElement)sender).Tag);AliasTab.IsChecked=index==0;UnitTab.IsChecked=index==1;FormatTab.IsChecked=index==2;AliasPanel.Visibility=index==0?Visibility.Visible:Visibility.Collapsed;UnitPanel.Visibility=index==1?Visibility.Visible:Visibility.Collapsed;FormatPanel.Visibility=index==2?Visibility.Visible:Visibility.Collapsed;}
 private async Task EditAliases(string market,bool append=false)
 {
  var choice=new ComboBox{Header="标准彩种",ItemsSource=new[]{"新澳门",pastedRules?"香港":"澳门"},SelectedIndex=market=="新澳门"?0:1,IsEnabled=append,HorizontalAlignment=HorizontalAlignment.Stretch};
  var input=new TextBox{Header="对应写法（每行一个）",Text=string.Join("\n",market=="新澳门"?newMacau:macau),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=120,MaxLength=500};
  choice.SelectionChanged+=(_,_)=>input.Text=string.Join("\n",choice.SelectedIndex==0?newMacau:macau);
  var error=new TextBlock{TextWrapping=TextWrapping.Wrap};var panel=new StackPanel{Spacing=14};panel.Children.Add(choice);panel.Children.Add(input);panel.Children.Add(new TextBlock{Text="优先匹配较长名称。保存后用于新消息，历史不自动改写。",TextWrapping=TextWrapping.Wrap});panel.Children.Add(error);
  var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=append?"添加彩种别名":"编辑彩种别名",Content=panel,PrimaryButtonText="保存别名",CloseButtonText="取消"};
  dialog.PrimaryButtonClick+=(_,args)=>{try{var values=input.Text.Split(['\n',',','，','、'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);var draft=choice.SelectedIndex==0?(pastedRules?Draft() with{PastedNewMacauAliases=values}:Draft() with{NewMacauAliases=values}):(pastedRules?Draft() with{HongKongAliases=values}:Draft() with{MacauAliases=values});draft.Validate();macau=(pastedRules?draft.HongKongAliases:draft.MacauAliases).ToArray();newMacau=(pastedRules?draft.CurrentNewMacauAliases:draft.NewMacauAliases).ToArray();RenderAliases();Status.Text="别名已编辑，请点击保存规则后生效。";}catch(ArgumentException ex){error.Text=ex.Message;args.Cancel=true;}};
  await DialogPresentation.ShowAsync(dialog);
 }
 private async void EditAliasesClick(object sender,RoutedEventArgs e)=>await EditAliases((string)((FrameworkElement)sender).Tag);
 private async void AddAliasClick(object sender,RoutedEventArgs e)=>await EditAliases("新澳门",true);
 internal void SelectPreviewTab(int index)=>TabClick(new Button{Tag=index.ToString()},new());
 internal void AssertPreviewTabs()=>MainWindow.AssertTabVisuals(AliasTab,UnitTab,FormatTab);
 internal Task PreviewAliasDialogAsync()=>EditAliases("新澳门");
 private async void EditUnitClick(object sender,RoutedEventArgs e){var enabled=new CheckBox{Content="将“米”按“元”识别（1:1）",IsChecked=MiEnabled.IsChecked};var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="金额单位",Content=enabled,PrimaryButtonText="确定",CloseButtonText="取消"};if(await DialogPresentation.ShowAsync(dialog)==ContentDialogResult.Primary)MiEnabled.IsChecked=enabled.IsChecked;}
 private void SaveClick(object sender,RoutedEventArgs e){try{store?.SaveParsingConfiguration(Draft());Status.Text="规则已保存在本机；历史消息未修改。";}catch(Exception ex)when(ex is ArgumentException or InvalidOperationException){Status.Text=ex.Message;}}
 private void CancelClick(object sender,RoutedEventArgs e)=>Reload();
 private bool pastedRules;
 internal void UsePastedRules(bool enabled){bool changed=pastedRules!=enabled;pastedRules=enabled;SecondMarketText.Text=enabled?"香港":"澳门";SecondMarketEdit.Tag=enabled?"香港":"澳门";DefaultMarketText.Text=enabled?"未写彩种：默认新澳门":"未写彩种：默认澳门";if(changed)Reload();CompareButton.Visibility=enabled?Visibility.Collapsed:Visibility.Visible;TailEnabled.Visibility=enabled?Visibility.Collapsed:Visibility.Visible;}
 private void TestClick(object sender,RoutedEventArgs e){try{var result=pastedRules?PastedBetParser.Parse(TestText.Text,Draft()):MessageClassification.Parse(TestText.Text,Draft());var reason=NumberBoardPolicy.ExclusionReason(new("preview","preview","试算",TestText.Text,MessageOrigin.Synthetic,DateTimeOffset.Now,result,result));TestResult.Text=result.IsRecognized?$"彩种　{MessageClassification.Market(result)}\n玩法　{MessageClassification.Play(result)}\n号码　{string.Join("、",result.Items.Select(x=>x.TargetDisplay))}\n单项金额　{string.Join("、",result.Items.Select(x=>x.Amount).Distinct())}元\n合计　{NumberBoardCsv.Money(result.Items.Sum(x=>x.Amount))}元"+(reason is null?"":"\n统计状态　"+reason):result.Evidence;}catch(ArgumentException ex){TestResult.Text=ex.Message;}}
 internal void AssertCurrentMarkets()
 {
  if(store is null||!pastedRules)throw new InvalidOperationException("Manual parser required");var saved=store.ParsingConfiguration();var count=store.Stats().Total;
  TestText.Text="49/20";TestClick(this,new());if(!TestResult.Text.Contains("彩种　新澳门"))throw new InvalidOperationException("Manual default market mismatch");
  macau=["香港","香港彩"];SaveClick(this,new());Reload();TestText.Text="香港彩平码49/30";TestClick(this,new());
  if(!TestResult.Text.Contains("彩种　香港")||!TestResult.Text.Contains("玩法　平码")||!TestResult.Text.Contains("30元")||SecondMarketText.Text!="香港"||store.Stats().Total!=count)throw new InvalidOperationException("Manual Hong Kong alias editor/preview failed");
  store.SaveParsingConfiguration(saved);Reload();TestText.Text="香港平码49/30";TestClick(this,new());
 }
 internal object RunSmoke()
 {
  if(store is null)throw new InvalidOperationException("Synthetic store required");var count=store.Stats().Total;TestText.Text="新澳特码07.19各20米";TestClick(this,new());if(!TestResult.Text.Contains("40元")||store.Stats().Total!=count)throw new InvalidOperationException("Parser preview wrote data or failed");
  TestText.Text="07.19各20米";TestClick(this,new());if(!TestResult.Text.Contains("彩种　澳门")||!TestResult.Text.Contains("40元")||store.Stats().Total!=count)throw new InvalidOperationException("Unmarked preview must default to Macau without writing messages");
  ZodiacTableBox.SelectedIndex=1;TestText.Text="新澳特牛龙狗各数10";TestClick(this,new());if(!TestResult.Text.Contains("120元")||!TestResult.Text.Contains("特码")||store.Stats().Total!=count)throw new InvalidOperationException("Zodiac per-number preview failed or wrote messages");SaveClick(this,new());Reload();if(ZodiacTableBox.SelectedIndex!=1)throw new InvalidOperationException("Selected table did not persist");ZodiacTableBox.SelectedIndex=0;
  ZodiacTableBox.SelectedIndex=1;TestText.Text="澳门特码，牛虎鼠各3一个数，羊各6一个数，01.02.各4米，12各9米，01.02.03.12.各2米";TestClick(this,new());if(!TestResult.Text.Contains("85元")||!TestResult.Text.Contains("重复")||store.Stats().Total!=count)throw new InvalidOperationException("Complete header-message preview failed or wrote messages");ZodiacTableBox.SelectedIndex=0;
  SlashEnabled.IsChecked=false;SaveClick(this,new());if(store.ParsingConfiguration().Slash)throw new InvalidOperationException("Parser configuration did not persist");Reload();SlashEnabled.IsChecked=true;SaveClick(this,new());TestText.Text="新澳特码07.19各20米";TestClick(this,new());return new{LocalSettings=true,DefaultMarketMacau=true,ZodiacTableSelection=true,CompleteHeaderMessage=true,DuplicatePreviewAdmission=true,PreviewNeverWritesMessages=true,RealWeChatRead=false};
 }
}
