using MessageAssistant.Core;
using MessageAssistant.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace MessageAssistant;

public sealed partial class AlertsWorkspace:UserControl
{
    private MessageStore? store;
    public event Action<MessageRecord>? OpenRecord;
    public Func<Task>? SendTest {get;set;}
    private IStartupControl? startup;
    public AlertsWorkspace()=>InitializeComponent();
    private void LayoutSizeChanged(object sender,SizeChangedEventArgs e)
    {
        bool stacked=ActualWidth<900;
        Grid.SetColumn(QuietEnd,stacked?0:1);Grid.SetRow(QuietEnd,stacked?1:0);
        Grid.SetColumnSpan(QuietStart,stacked?2:1);Grid.SetColumnSpan(QuietEnd,stacked?2:1);
    }
    internal void AssertTimeFieldsVisible()
    {
        foreach(var picker in new[]{QuietStart,QuietEnd})
        {
            if(MainWindow.FindVisualName(picker,"MinuteTextBlock") is not TextBlock minute||string.IsNullOrWhiteSpace(minute.Text))throw new InvalidOperationException("Minute field is missing");
            var bounds=minute.TransformToVisual(picker).TransformBounds(new Windows.Foundation.Rect(0,0,minute.ActualWidth,minute.ActualHeight));
            if(bounds.Left<0||bounds.Right>picker.ActualWidth+1)throw new InvalidOperationException("Minute field is clipped");
        }
    }
    public async Task SetStartupAsync(IStartupControl provider){startup=provider;try{var state=await provider.ReadAsync();StartupOption.IsOn=state.Enabled;StartupStatus.Text=state.Detail;}catch(Exception ex){StartupStatus.Text="启动设置读取失败（0x"+ex.HResult.ToString("X8")+"）。";}}
    private async void SaveStartupClick(object sender,RoutedEventArgs e){SaveStartupButton.IsEnabled=false;try{if(startup is null)throw new InvalidOperationException("此窗口未连接系统启动设置。");var state=await startup.SetAsync(StartupOption.IsOn==true);StartupOption.IsOn=state.Enabled;StartupStatus.Text=state.Detail;}catch(Exception ex){StartupStatus.Text=ex is InvalidOperationException?ex.Message:"启动设置保存失败（0x"+ex.HResult.ToString("X8")+"）。";}finally{SaveStartupButton.IsEnabled=true;}}
    internal async Task<object> RunStartupSmokeAsync(){var fake=new StartupFixture();await SetStartupAsync(fake);StartupOption.IsOn=true;SaveStartupClick(this,new());await Task.Delay(20);if(!fake.Enabled||fake.Writes!=1||!StartupStatus.Text.Contains("Synthetic"))throw new InvalidOperationException("Startup UI did not apply the selected value");StartupOption.IsOn=false;SaveStartupClick(this,new());await Task.Delay(20);if(fake.Enabled||fake.Writes!=2)throw new InvalidOperationException("Startup UI did not disable");return new{SyntheticOnly=true,UserChoiceApplied=true,RegistryModified=false};}
    private sealed class StartupFixture:IStartupControl{public bool Enabled;public int Writes;public Task<StartupState> ReadAsync()=>Task.FromResult(new StartupState(Enabled,"Synthetic startup state"));public Task<StartupState> SetAsync(bool enabled){Enabled=enabled;Writes++;return ReadAsync();}}
    public void Configure(MessageStore source){store=source;var settings=source.AlertSettings();EnabledOption.IsOn=settings.Enabled;QuietOption.IsOn=settings.QuietEnabled;QuietStart.Time=TimeSpan.FromMinutes(settings.QuietStartMinute);QuietEnd.Time=TimeSpan.FromMinutes(settings.QuietEndMinute);Refresh();}
    public void Refresh(){if(store is null)return;var rows=store.Alerts();History.ItemsSource=rows;Empty.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;}
    private void SaveAllSettingsClick(object sender,RoutedEventArgs e){if(SaveAlerts())SaveStartupClick(sender,e);}
    private void OpenRowClick(object sender,RoutedEventArgs e){if(sender is FrameworkElement{DataContext:AlertRecord row}){History.SelectedItem=row;OpenClick(sender,e);}}
    private void SaveClick(object sender,RoutedEventArgs e)=>SaveAlerts();
    private bool SaveAlerts(){try{if(store is null)return false;store.SaveAlertSettings(new(EnabledOption.IsOn,QuietOption.IsOn,(int)QuietStart.Time.TotalMinutes,(int)QuietEnd.Time.TotalMinutes));Status.Text="提醒设置已保存。";Refresh();return true;}catch(Exception ex){Status.Text=ex is ArgumentException?ex.Message:"设置保存失败（0x"+ex.HResult.ToString("X8")+"）。";return false;}}
    private async void TestClick(object sender,RoutedEventArgs e){TestButton.IsEnabled=false;try{if(SendTest is null)throw new InvalidOperationException("此窗口未连接Windows提醒；隔离测试窗口不发送真实通知，正常窗口请检查通知组件是否可用。");await SendTest();Status.Text="测试提醒已提交Windows；若未显示，请检查系统通知和专注模式。";}catch(Exception ex){Status.Text=ex is InvalidOperationException?ex.Message:"提醒提交失败（0x"+ex.HResult.ToString("X8")+"）。";}finally{TestButton.IsEnabled=true;}}
    private void RefreshClick(object sender,RoutedEventArgs e)=>Refresh();
    private void OpenClick(object sender,RoutedEventArgs e){if(History.SelectedItem is not AlertRecord alert){Status.Text="先选择一条提醒记录。";return;}var message=store?.Find(alert.MessageId);if(message is null){Status.Text="对应消息已删除。";return;}OpenRecord?.Invoke(message);}
    private async void ClearClick(object sender,RoutedEventArgs e){if(store is null)return;var answer=await new ContentDialog{XamlRoot=XamlRoot,Title="清理已结束的提醒记录？",Content="不会删除消息、规则或尚待处理的提醒。",PrimaryButtonText="清理记录",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close}.ShowAsync();if(answer==ContentDialogResult.Primary){store.ClearAlertHistory();Refresh();}}
    public object RunSmoke(){if(store is null)throw new InvalidOperationException("Synthetic store required");QuietOption.IsOn=true;QuietStart.Time=TimeSpan.FromHours(22);QuietEnd.Time=TimeSpan.FromHours(8);SaveClick(this,new());if(store.AlertSettings()!=new AlertSettings(true,true,1320,480))throw new InvalidOperationException("Alert settings did not persist");QuietEnd.Time=QuietStart.Time;SaveClick(this,new());if(!Status.Text.Contains("不同"))throw new InvalidOperationException("Invalid quiet time accepted");Configure(store);return new{SyntheticOnly=true,SettingsPersisted=true,InlineValidation=true,RealNotificationSent=false};}
}
