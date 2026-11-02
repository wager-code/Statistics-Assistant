using MessageAssistant.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MessageAssistant;
public sealed partial class ParserWorkspace
{
 private ContentDialog? activeComparison;
 private void CancelComparison(){comparisonCancellation?.Cancel();activeComparison?.Hide();}
 private async void CompareClick(object sender,RoutedEventArgs e)
 {
  try{await ShowComparisonAsync();}
  catch(OperationCanceledException){Status.Text="对比已取消。";}
  catch(Exception ex){Status.Text="对比失败："+MessageAssistant.Receiving.MonitoringError.Describe(ex);}
 }
 private async Task ShowComparisonAsync()
 {
  var source=store;if(source is null)return;
  var draft=Draft();draft.Validate();
  comparisonCancellation?.Cancel();using var cancellation=new CancellationTokenSource();comparisonCancellation=cancellation;
  CompareButton.IsEnabled=false;
  try{
   var report=await Task.Run(()=>source.CompareParsingConfiguration(draft,cancellation.Token),cancellation.Token);
   cancellation.Token.ThrowIfCancellationRequested();if(store!=source||!IsLoaded)return;
   await ShowComparisonReportAsync(report);
  }finally{if(comparisonCancellation==cancellation){comparisonCancellation=null;CompareButton.IsEnabled=true;}}
 }
 private async Task<ContentDialogResult> ShowComparisonReportAsync(ParserComparisonReport report)
 {
  var panel=new StackPanel{Spacing=12,Width=650};
  panel.Children.Add(new TextBlock{Text=$"本机记录 {report.Available}条 · 本次对比 {report.Rows.Count}条"+(report.Truncated?"（仅最近1000条）":""),TextWrapping=TextWrapping.Wrap});
  panel.Children.Add(new TextBlock{Text=$"规则变化 {report.Changed}条 · 与历史结果不同 {report.StoredDifferences}条 · 保留人工结果 {report.Protected}条",TextWrapping=TextWrapping.Wrap});
  panel.Children.Add(new TextBlock{Text=$"样本金额：当前 {NumberBoardCsv.Money(report.Current.CombinedAmount)}元 → 草稿试算 {NumberBoardCsv.Money(report.Trial.CombinedAmount)}元",FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
  panel.Children.Add(new TextBlock{Text="仅试算未复核记录；已复核、退回或排除的记录保持现值。包含样本中的模拟记录；不是正式统计，也不会回写历史。",FontSize=12,Foreground=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gray),TextWrapping=TextWrapping.Wrap});
  var changed=report.Rows.Where(x=>x.RuleChanged||x.StoredChanged).ToArray();
  if(changed.Length==0){panel.Children.Add(new TextBlock{Text=report.Rows.Count==0?"暂无本地记录，可先在右侧输入测试文本。":"样本中未发现结构化结果差异。",TextWrapping=TextWrapping.Wrap});}
  else{
   var list=new ListView{MaxHeight=120,SelectionMode=ListViewSelectionMode.Single,ItemsSource=changed.Select(x=>x.Heading+"\n"+x.Preview).ToArray(),SelectedIndex=0};
   var columns=new Grid{ColumnSpacing=8};var values=new List<TextBlock>();
   foreach(var title in new[]{"当前保存","原规则重算","草稿试算"}){
    int index=values.Count;columns.ColumnDefinitions.Add(new ColumnDefinition());
    var value=new TextBlock{IsTextSelectionEnabled=true,TextWrapping=TextWrapping.Wrap,FontSize=13};values.Add(value);
    var card=new StackPanel{Spacing=8};card.Children.Add(new TextBlock{Text=title,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});card.Children.Add(new ScrollViewer{Content=value,MaxHeight=125,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
    var border=new Border{Padding=new Thickness(10),CornerRadius=new CornerRadius(4),Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(index==2?Windows.UI.Color.FromArgb(255,231,247,239):Windows.UI.Color.FromArgb(255,247,249,251)),Child=card};Grid.SetColumn(border,index);columns.Children.Add(border);
   }
   var protection=new TextBlock{FontSize=12,TextWrapping=TextWrapping.Wrap};
   void Refresh(){var row=changed[Math.Max(0,list.SelectedIndex)];values[0].Text=ParserComparison.Describe(row.Stored.Current);values[1].Text=ParserComparison.Describe(row.SavedRules);values[2].Text=ParserComparison.Describe(row.DraftRules);protection.Text=row.Protected?"此条人工状态受保护，试算金额保持当前值。":"";}
   list.SelectionChanged+=(_,_)=>Refresh();Refresh();panel.Children.Add(list);panel.Children.Add(columns);panel.Children.Add(protection);
  }
  var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="规则修改前对比",Content=new ScrollViewer{Content=panel,MaxHeight=420,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},CloseButtonText="关闭",DefaultButton=ContentDialogButton.Close};activeComparison=dialog;
  try{return await DialogPresentation.ShowAsync(dialog);}finally{if(activeComparison==dialog)activeComparison=null;}
 }
 internal async Task<object> RunComparisonSmokeAsync()
 {
  if(store is null)throw new InvalidOperationException("Synthetic store required");
  var before=store.Stats();var config=store.ParsingConfiguration();
  EachEnabled.IsChecked=false;var report=store.CompareParsingConfiguration(Draft());
  if(report.Changed==0||store.Stats()!=before||store.ParsingConfiguration().Each!=config.Each)throw new InvalidOperationException("Comparison altered data/config or missed format impact");
  await ShowComparisonAsync();Reload();
  if(store.Stats()!=before)throw new InvalidOperationException("Closing comparison altered messages");
  return new{ReadOnly=true,DraftImpact=true,CancelDoesNotApply=true,SampleLimit=ParserComparison.MaxRecords,RealWeChatRead=false};
 }
}
