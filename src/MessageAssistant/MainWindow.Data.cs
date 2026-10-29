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
        }
        catch(Exception ex){ImportStatusText.Text=ex is ArgumentException or InvalidOperationException?ex.Message:$"导入预览失败（0x{ex.HResult:X8}），没有写入消息。";}
        finally{ChooseImportButton.IsEnabled=true;}
    }
    private async Task LoadImportPreviewAsync(string extension,byte[] bytes)
    {
        var rows=TextImport.Parse(extension,bytes);var preview=await Task.Run(()=>Service.PreviewImports(rows));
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
        var results=Service.Import(importRows);importRows=null;CommitImportButton.IsEnabled=false;
        ImportStatusText.Text=$"导入完成：新增{results.Count(x=>!x.Duplicate)}条，重复{results.Count(x=>x.Duplicate)}条；未归类消息同样保留。";
        UpdateCounts();Show(ImportStatusText.Text);
    });
    private async void RestoreClick(object sender,RoutedEventArgs e)
    {
        try
        {
            var file=await OpenPicker(".db").PickSingleFileAsync();if(file is null)return;
            var choice=await new ContentDialog { XamlRoot=Root.XamlRoot,Title="恢复这份数据库备份？",Content="将先暂停接收并备份当前数据，再替换消息、规则、人工经验和群配置。恢复后自动连接备份中已开启的群。请选择本软件的备份，不要选择微信数据库。",PrimaryButtonText="备份当前数据并恢复",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close }.ShowAsync();
            if(choice!=ContentDialogResult.Primary)return;
            await StopForDataRestoreAsync();
            string preserved;
            try{preserved=Store.RestoreBackup(file.Path,resumeConfiguredReception:captureEnabled);}
            finally{if(captureEnabled){Store.SaveAutoReceiveConfiguredGroups(true);_ = PollCaptureAsync();}}
            MonitorPage.Configure(Store);UpdateCounts();RefreshRules();_selectedId=null;_lastSavedId=null;ClearInspector();importRows=null;CommitImportButton.IsEnabled=false;ImportPreviewList.ItemsSource=null;
            Show("恢复完成，正在自动连接已开启的群。恢复前的数据已保存到："+preserved);
        }
        catch(Exception ex){Show(ex is ArgumentException or InvalidOperationException or InvalidDataException?ex.Message:$"恢复未完成（0x{ex.HResult:X8}）；请保留原数据库和备份。",true);}
    }
}
