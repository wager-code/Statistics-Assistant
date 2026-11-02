namespace MessageAssistant;
public sealed partial class MainWindow
{
    public void PrepareLivePreview(string directory) {SelectPage("receive");ReceivePage.ConfigureLiveDiagnostic(directory);}
    public void ShowMonitorDirectory(string? path){if(path!=null)MonitorPage.ImportCurrentSessionDirectory(path);SelectPage("monitors");}
    public async Task<object> RunMonitorSmokeAsync(string directory)
    {
        if(!Root.IsLoaded){var ready=new TaskCompletionSource();Microsoft.UI.Xaml.RoutedEventHandler? loaded=null;loaded=(_,_)=>{Root.Loaded-=loaded;ready.TrySetResult();};Root.Loaded+=loaded;await ready.Task;}
        if(captureEnabled||Store.Stats().Total!=0||Store.MonitorTargets().Length!=0)throw new InvalidOperationException("监控页面自检需要空的隔离数据库和关闭真实接收。");
        if(Navigation.Items.OfType<Microsoft.UI.Xaml.Controls.ListBoxItem>().Single(x=>x.Tag?.ToString()=="receive").Visibility!=Microsoft.UI.Xaml.Visibility.Collapsed)throw new InvalidOperationException("Advanced receive diagnostics leaked into default navigation");
        SelectPage("monitors");var result=MonitorPage.RunSyntheticSmoke();var unconfirmed=await MonitorPage.RunUnconfirmedDirectorySmokeAsync();var automatic=await MonitorPage.RunAutomaticDirectorySmokeAsync();var listFilters=await MonitorPage.RunListFiltersSmokeAsync();
        await RefreshOverviewAsync();var groupId=await MonitorPage.RunRecordNavigationSmokeAsync(false);if(_page!="messages"||GroupSearchBox.Text!=groupId)throw new InvalidOperationException("Group records did not open by stable ID");SelectPage("monitors");var peerId=await MonitorPage.RunRecordNavigationSmokeAsync(true);if(_page!="messages"||GroupSearchBox.Text!=peerId)throw new InvalidOperationException("Private records did not open by stable ID");SelectPage("monitors");
        var toggles=await MonitorPage.RunToggleIsolationSmokeAsync();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380,1200));await Task.Delay(200);await CaptureRootAsync(directory,"monitor-groups-wide.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040,1200));await Task.Delay(200);await CaptureRootAsync(directory,"monitor-groups-compact.png");
        MonitorPage.ShowPrivatePreview();await Task.Delay(200);await CaptureRootAsync(directory,"monitor-private-compact.png");
        return new{Success=true,Monitors=result,UnconfirmedDirectory=unconfirmed,AutomaticDirectory=automatic,ListFilters=listFilters,ToggleIsolation=toggles,ConversationRecordNavigationVerified=true,MainDatabaseRecords=Store.Stats().Total,SyntheticOnly=true};
    }
    public async Task<object> RunReceiveSmokeAsync(string directory)
    {
        if(!Root.IsLoaded) {
            var ready=new TaskCompletionSource();Microsoft.UI.Xaml.RoutedEventHandler? loaded=null;
            loaded=(_,_)=>{Root.Loaded-=loaded;ready.TrySetResult();};Root.Loaded+=loaded;await ready.Task;
        }
        if(Store.Stats().Total!=0) throw new InvalidOperationException("接收页面自检只能运行在空的临时数据库。");
        SelectPage("receive");
        var result=await ReceivePage.RunSyntheticSmokeAsync();
        if(Store.Stats().Total!=0) throw new InvalidOperationException("接收暂存意外进入了主数据库。");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380,1400));await Task.Delay(200);
        await CaptureRootAsync(directory,"receive-wide.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040,1400));await Task.Delay(200);
        await CaptureRootAsync(directory,"receive-compact.png");
        ReceivePage.ShowUnknownPreview();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380,1400));await Task.Delay(200);
        await CaptureRootAsync(directory,"receive-unclassified.png");
        ReceivePage.Shutdown();
        return new {Success=true,Receiving=result,MainDatabaseRecords=Store.Stats().Total,SyntheticOnly=true};
    }
}
