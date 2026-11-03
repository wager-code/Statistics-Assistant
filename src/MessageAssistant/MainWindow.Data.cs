using MessageAssistant.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace MessageAssistant;
public sealed partial class MainWindow
{
    private IReadOnlyList<ImportedMessage>? importRows;
    private FileOpenPicker OpenPicker(params string[] extensions)
    {
        var picker=new FileOpenPicker { SuggestedStartLocation=PickerLocationId.DocumentsLibrary };
        foreach(var extension in extensions)picker.FileTypeFilter.Add(extension);
        WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));return picker;
    }
    private async void ChooseImportClick(object sender,RoutedEventArgs e)
    {
        importRows=null;CommitImportButton.IsEnabled=false;ImportPreviewList.ItemsSource=null;
        try
        {
            var file=await OpenPicker(".txt",".csv",".json").PickSingleFileAsync();if(file is null)return;
            ChooseImportButton.IsEnabled=false;ImportStatusText.Text="正在解析文件，尚未写入数据库…";
            if(new FileInfo(file.Path).Length>TextImport.MaxBytes)throw new ArgumentException("导入文件不能超过5MB。");
            await LoadImportPreviewAsync(file.FileType,await File.ReadAllBytesAsync(file.Path));
            await ShowImportDialogAsync(file.Name);
        }
        catch(Exception ex){ImportStatusText.Text=ex is ArgumentException or InvalidOperationException?ex.Message:$"导入预览失败（0x{ex.HResult:X8}），没有写入消息。";}
        finally{ChooseImportButton.IsEnabled=true;}
    }
    private async Task LoadImportPreviewAsync(string extension,byte[] bytes)
    {
        var rows=TextImport.Parse(extension,bytes);var preview=await Task.Run(()=>Service.PreviewImports(rows,_manualEntry));
        importRows=rows;ImportPreviewList.ItemsSource=rows.Take(30).Select((row,i)=>new BatchPreview(row.Row,row.Text,preview[i])).ToArray();
        ImportStatusText.Text=$"待导入{rows.Count}条 · 已识别{preview.Count(x=>x.IsRecognized)}条 · 未归类{preview.Count(x=>!x.IsRecognized)}条。预览前30条，确认后全量导入并去重。";
        CommitImportButton.IsEnabled=true;
    }
    public async Task<object> RunDataWorkflowSmokeAsync(string directory)
    {
        if(!Root.IsLoaded){var ready=new TaskCompletionSource();RoutedEventHandler? loaded=null;loaded=(_,_)=>{Root.Loaded-=loaded;ready.TrySetResult();};Root.Loaded+=loaded;await ready.Task;}
        if(captureEnabled||Store.Stats().Total!=0)throw new InvalidOperationException("Data smoke needs isolated empty data and no live receiver.");
        SelectPage("data");await LoadImportPreviewAsync(".txt",System.Text.Encoding.UTF8.GetBytes("49/20\n普通合成文字"));
        if(Store.Stats().Total!=0||!CommitImportButton.IsEnabled)throw new InvalidOperationException("Import preview wrote data or failed.");
        CommitImportClick(this,new RoutedEventArgs());
        if(Store.Stats().Total!=2||Store.Stats().Recognized!=1)throw new InvalidOperationException("Import UI commit failed.");
        await LoadImportPreviewAsync(".txt",System.Text.Encoding.UTF8.GetBytes("49/20\n普通合成文字"));CommitImportClick(this,new RoutedEventArgs());
        if(Store.Stats().Total!=2)throw new InvalidOperationException("Import UI duplicate failed.");
        string backup=Path.Combine(directory,"synthetic-backup.db");Store.Backup(backup);
        Service.Submit("11/30","合成后续输入",MessageOrigin.Synthetic);
        await StopForDataRestoreAsync();string prior=Store.RestoreBackup(backup);MonitorPage.Configure(Store);UpdateCounts();
        if(Store.Stats().Total!=2||Store.AutoReceiveConfiguredGroups()||!File.Exists(prior))throw new InvalidOperationException("Restore UI workflow failed.");
        PageSubtitle.Text="合成数据验收：导入预览 → 去重入库 → 备份恢复；真实接收关闭。";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380,1100));await Task.Delay(160);await CaptureRootAsync(directory,"data-workflow-wide.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040,1100));await Task.Delay(160);await CaptureRootAsync(directory,"data-workflow-compact.png");
        SelectPage("overview");await RefreshOverviewAsync();
        if(_numberBoardSnapshot?.NumberAmount!=20)throw new InvalidOperationException("Restored overview mismatch.");
        return new{Success=true,SyntheticOnly=true,LiveReceiverEnabled=captureEnabled,PreviewWithoutWrite=true,Imported=2,DuplicateReimportCountedOnce=true,RestorePreservedPreviousDatabase=true,AutoReceiveAfterRestore=false,NumberAmount=20};
    }
    private void CommitImportClick(object sender,RoutedEventArgs e)=>Run(()=>
    {
        if(importRows is null)throw new InvalidOperationException("请先选择文件并查看预览。");
        var results=Service.Import(importRows,_manualEntry);importRows=null;CommitImportButton.IsEnabled=false;
        ImportStatusText.Text=$"导入完成：新增{results.Count(x=>!x.Duplicate)}条，重复{results.Count(x=>x.Duplicate)}条；未归类消息同样保留。";
        UpdateCounts();Show(ImportStatusText.Text);
    });
    private async void RestoreClick(object sender,RoutedEventArgs e)
    {
        try
        {
            var file=await OpenPicker(".db").PickSingleFileAsync();if(file is null)return;
            if(!await ConfirmRestoreAsync(file.Path))return;
            await StopForDataRestoreAsync();
            string preserved;
            try{preserved=Store.RestoreBackup(file.Path,resumeConfiguredReception:captureEnabled);}
            finally{if(!_manualEntry)ResumeAlerts();if(captureEnabled){Store.SaveAutoReceiveConfiguredGroups(true);_ = PollCaptureAsync();}}
            MonitorPage.Configure(Store);ParserPage.Configure(Store);ParserPage.Reload();UpdateCounts();RefreshRules();_selectedId=null;_lastSavedId=null;ClearInspector();importRows=null;CommitImportButton.IsEnabled=false;ImportPreviewList.ItemsSource=null;
            if(_manualEntry){var sessions=Store.ManualSessions();SelectManualSession(sessions.FirstOrDefault(x=>x.Id==Store.ActiveManualSession())??sessions.FirstOrDefault());}
            Show((_manualEntry?"恢复完成，本地记录已载入。恢复前的数据已保存到：":"恢复完成，正在自动连接已开启的群。恢复前的数据已保存到：")+preserved);
        }
        catch(Exception ex){Show(ex is ArgumentException or InvalidOperationException or InvalidDataException?ex.Message:$"恢复未完成（0x{ex.HResult:X8}）；请保留原数据库和备份。",true);}
    }
    private async Task<bool> ConfirmRestoreAsync(string path)
    {
            long rows=await Task.Run(()=>Store.InspectBackup(path));
            var panel=new StackPanel{Spacing=14};panel.Children.Add(new TextBlock{Text=Path.GetFileName(path),FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});panel.Children.Add(new TextBlock{Text=$"文件时间　{TimeZoneInfo.ConvertTime(new DateTimeOffset(File.GetLastWriteTimeUtc(path)),OverviewTime.Zone):yyyy-MM-dd HH:mm}\n所属账号　已通过当前工作区校验\n消息数量　{rows}条",TextWrapping=TextWrapping.Wrap});panel.Children.Add(new InfoBar{IsOpen=true,IsClosable=false,Severity=InfoBarSeverity.Warning,Message="恢复前自动备份当前数据，并暂时停止接收。"});panel.Children.Add(new TextBlock{Text="恢复后按保存的监控开关重新连接。",TextWrapping=TextWrapping.Wrap});
            var choice=await DialogPresentation.ShowAsync(new ContentDialog { XamlRoot=Root.XamlRoot,Title="恢复本地备份",Content=panel,PrimaryButtonText="备份当前库并恢复",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close });
            return choice==ContentDialogResult.Primary;
    }
    private async void OpenDataFolderClick(object sender,RoutedEventArgs e)
    {
        try{var folder=await Windows.Storage.StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(Store.DatabasePath)!);if(!await Windows.System.Launcher.LaunchFolderAsync(folder))Show("未能打开本机数据目录。",true);}catch(Exception){Show("未能打开本机数据目录。",true);}
    }
    private async Task ShowImportDialogAsync(string fileName)
    {
        if(importRows is null)return;var rows=importRows;var decisions=Service.PreviewImports(rows,_manualEntry);var table=new StackPanel{Spacing=8};
        foreach(var pair in rows.Zip(decisions).Take(30)){var row=new Grid{ColumnSpacing=12};row.ColumnDefinitions.Add(new(){Width=new GridLength(2,GridUnitType.Star)});row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=new GridLength(80)});row.Children.Add(new TextBlock{Text=pair.First.Text,TextWrapping=TextWrapping.Wrap,MaxLines=2});var category=new TextBlock{Text=pair.Second.IsRecognized?MessageClassification.Market(pair.Second)+" · "+MessageClassification.Play(pair.Second):"待处理",TextWrapping=TextWrapping.Wrap};Grid.SetColumn(category,1);row.Children.Add(category);var amount=new TextBlock{Text=pair.Second.IsRecognized?NumberBoardCsv.Money(pair.Second.Items.Sum(x=>x.Amount))+"元":"—"};Grid.SetColumn(amount,2);row.Children.Add(amount);table.Children.Add(row);}
        var body=new StackPanel{Spacing=14,MinWidth=540};body.Children.Add(new TextBlock{Text=$"{fileName}\n共{rows.Count}条，来源：手动导入。",TextWrapping=TextWrapping.Wrap});body.Children.Add(new ScrollViewer{Content=table,MaxHeight=360});var status=new TextBlock{Text="确认后保存到本机；无法识别的内容仍保留。",TextWrapping=TextWrapping.Wrap};body.Children.Add(status);
        var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="导入预览",Content=body,PrimaryButtonText=$"确认导入{rows.Count}条",CloseButtonText="取消"};dialog.PrimaryButtonClick+=(_,args)=>{CommitImportClick(this,new());if(importRows!=null){args.Cancel=true;status.Text=Notice.Message;}};
        await DialogPresentation.ShowAsync(dialog);
    }
}
