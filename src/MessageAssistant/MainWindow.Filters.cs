using MessageAssistant.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
namespace MessageAssistant;
public sealed partial class MainWindow
{
 private string _overviewMarket="",_overviewPlay="",_reviewMarket="",_reviewPlay="";
 private bool syncingConversations;
 private sealed record ConversationChoice(string Label,string Id){public override string ToString()=>Label;}
 private void RefreshOverviewConversations()
 {
  if(_store is null)return;syncingConversations=true;
  try{var choices=new[]{new ConversationChoice(_manualEntry?"全部录入群":"全部监控群","")}.Concat(_manualEntry?Store.ManualSessions().Select(x=>new ConversationChoice(x.Name,x.Scope)):Store.MonitorTargets().Where(x=>x.Kind==ConversationKind.Group).Select(x=>new ConversationChoice(x.Heading,x.TargetId))).ToArray();OverviewConversationBox.ItemsSource=choices;OverviewConversationBox.SelectedItem=choices.FirstOrDefault(x=>x.Id==OverviewGroupBox.Text)??choices[0];}
  finally{syncingConversations=false;}
 }
 private async void OverviewConversationChanged(object sender,SelectionChangedEventArgs e){if(!_initialized||syncingConversations||OverviewConversationBox.SelectedItem is not ConversationChoice choice)return;OverviewGroupBox.Text=choice.Id;await RefreshOverviewAsync();}
 private static void Segment(ToggleButton button,bool selected)
 {
  button.IsChecked=selected;button.Background=new SolidColorBrush(selected?Microsoft.UI.ColorHelper.FromArgb(255,225,243,236):Microsoft.UI.Colors.White);button.Foreground=new SolidColorBrush(selected?Microsoft.UI.ColorHelper.FromArgb(255,0,134,93):Microsoft.UI.ColorHelper.FromArgb(255,17,24,39));
 }
 private void ClassificationSegments(){if(_allPlayButton!=null)Segment(_allPlayButton,_overviewPlay.Length==0);Segment(MarketMacau,_overviewMarket==MarketMacau.Tag?.ToString());Segment(MarketNewMacau,_overviewMarket==MarketNewMacau.Tag?.ToString());Segment(MarketPending,_overviewMarket=="待确认");Segment(PlaySpecial,_overviewPlay=="特码");Segment(PlayPlain,_overviewPlay=="平码");Segment(PlayFlat,_overviewPlay=="平特");Segment(PlayTail,_overviewPlay=="尾组");}
 private async void MarketClick(object sender,RoutedEventArgs e){var button=(ToggleButton)sender;_overviewMarket=button.IsChecked==true?(string)button.Tag:"";ClassificationSegments();await RefreshOverviewAsync();}
 private async void PlayClick(object sender,RoutedEventArgs e){var button=(ToggleButton)sender;_overviewPlay=button.IsChecked==true?(string)button.Tag:"";ClassificationSegments();await RefreshOverviewAsync();}
 private async void ClearClassificationClick(object sender,RoutedEventArgs e){_overviewMarket=_overviewPlay="";ClassificationSegments();await RefreshOverviewAsync();}
 private void OpenAnalysisClick(object sender,RoutedEventArgs e){BoardAnalysisExpander.IsExpanded=true;var parent=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(BoardAnalysisExpander) as FrameworkElement;if(parent!=null)parent.Visibility=Visibility.Visible;}
 private async void DateRangeClick(object sender,RoutedEventArgs e)
 {
  bool messages=sender is FrameworkElement{Tag:"messages"};
  var periods=new[]{OverviewPeriod.Today,OverviewPeriod.Yesterday,OverviewPeriod.Last7Days,OverviewPeriod.ThisWeek,OverviewPeriod.PreviousWeek,OverviewPeriod.SelectedWeek,OverviewPeriod.ThisMonth,OverviewPeriod.PreviousMonth,OverviewPeriod.SelectedMonth,OverviewPeriod.Last30Days,OverviewPeriod.SingleDate,OverviewPeriod.Custom,OverviewPeriod.AllTime};
  string[] names=["今天","昨天","最近7天","本周","上周","按周选择","本月","上月","按月选择","最近30天","指定日期","自定义","全部时间"];
  var list=new ListBox{ItemsSource=names,SelectedIndex=Array.IndexOf(periods,SelectedPeriod),Width=120,Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent)};
  var start=new CalendarDatePicker{Header="开始日期",Date=OverviewStartDate.Date,HorizontalAlignment=HorizontalAlignment.Stretch};
  var end=new CalendarDatePicker{Header="结束日期",Date=OverviewEndDate.Date,HorizontalAlignment=HorizontalAlignment.Stretch};
  var firstTime=new TimePicker{Header="开始时间",ClockIdentifier="24HourClock",Time=OverviewStartTime.Time,HorizontalAlignment=HorizontalAlignment.Stretch};
  var lastTime=new TimePicker{Header="结束时间",ClockIdentifier="24HourClock",Time=OverviewEndTime.Time,HorizontalAlignment=HorizontalAlignment.Stretch};
  var selected=new CalendarDatePicker{Header="选择日期",Date=OverviewSingleDate.Date,HorizontalAlignment=HorizontalAlignment.Stretch};
  var summary=new TextBlock{TextWrapping=TextWrapping.Wrap};var error=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=new SolidColorBrush(Microsoft.UI.Colors.Firebrick)};
  var fields=new StackPanel{Spacing=12};fields.Children.Add(selected);fields.Children.Add(start);fields.Children.Add(firstTime);fields.Children.Add(end);fields.Children.Add(lastTime);fields.Children.Add(summary);fields.Children.Add(error);
  var grid=new Grid{ColumnSpacing=18,Width=680};grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});grid.Children.Add(list);Grid.SetColumn(fields,1);grid.Children.Add(fields);
  TimeWindow? Window(){var period=periods[Math.Max(0,list.SelectedIndex)];if(period==OverviewPeriod.Custom){if(start.Date is null||end.Date is null)throw new ArgumentException("请选择起止日期。");return OverviewTime.Custom(start.Date.Value.Date,firstTime.Time,end.Date.Value.Date,lastTime.Time);}if(period is OverviewPeriod.SingleDate or OverviewPeriod.SelectedWeek or OverviewPeriod.SelectedMonth&&selected.Date is null)throw new ArgumentException("请选择日期。");return OverviewTime.Preset(period,OverviewTime.LocalNow,selected.Date?.Date);}
  void Mode(){var period=periods[Math.Max(0,list.SelectedIndex)];bool custom=period==OverviewPeriod.Custom;foreach(var f in new FrameworkElement[]{start,end,firstTime,lastTime}){f.Visibility=Visibility.Visible;((Control)f).IsEnabled=custom;};selected.Visibility=period is OverviewPeriod.SingleDate or OverviewPeriod.SelectedWeek or OverviewPeriod.SelectedMonth?Visibility.Visible:Visibility.Collapsed;selected.Header=period==OverviewPeriod.SelectedWeek?"选择该周中的一天（周一至周日）":period==OverviewPeriod.SelectedMonth?"选择该月中的一天":"选择日期";try{var w=Window();summary.Text=w is null?"全部本地历史":OverviewTime.Describe(w);error.Text="";}catch(ArgumentException ex){error.Text=ex.Message;}}
  list.SelectionChanged+=(_,_)=>Mode();selected.DateChanged+=(_,_)=>Mode();start.DateChanged+=(_,_)=>Mode();end.DateChanged+=(_,_)=>Mode();firstTime.TimeChanged+=(_,_)=>Mode();lastTime.TimeChanged+=(_,_)=>Mode();Mode();
  var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="选择统计时间",Content=grid,PrimaryButtonText="应用筛选",CloseButtonText="取消"};TimeWindow? applied=null;
  dialog.PrimaryButtonClick+=(_,args)=>{try{applied=Window();}catch(ArgumentException ex){error.Text=ex.Message;args.Cancel=true;}};
  if(await DialogPresentation.ShowAsync(dialog)!=ContentDialogResult.Primary)return;
  var choice=periods[Math.Max(0,list.SelectedIndex)];
  if(messages){_reviewWindow=applied;_reviewScopeName=names[list.SelectedIndex];RefreshMessages();return;}
  _overviewInitializing=true;SelectOverviewPeriod(choice);OverviewSingleDate.Date=selected.Date;OverviewStartDate.Date=start.Date;OverviewEndDate.Date=end.Date;OverviewStartTime.Time=firstTime.Time;OverviewEndTime.Time=lastTime.Time;_overviewInitializing=false;UpdateOverviewMode();await RefreshOverviewAsync();
 }
}
