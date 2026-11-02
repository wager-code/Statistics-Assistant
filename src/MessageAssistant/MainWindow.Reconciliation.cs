using MessageAssistant.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    private async void SaveReconciliationClick(object sender,RoutedEventArgs e)=>await SaveCurrentReconciliationAsync();
    private async Task SaveCurrentReconciliationAsync()
    {
        try{
            var filter=_overviewSnapshot?.Filter??throw new InvalidOperationException("请先应用有效的统计范围。");
            var result=await Task.Run(()=>Store.SaveReconciliation(filter));
            if(!_overviewClosed)Show(result.Existing?"同范围数据没有变化，保留已有对账快照。":"对账快照已保存在本机；后续消息和纠正不会改写它，可从更多菜单查看和导出。");
        }catch(Exception ex){if(!_overviewClosed)Show("保存对账快照失败："+MessageAssistant.Receiving.MonitoringError.Describe(ex),true);}
    }
    private async Task<object> RunReconciliationSmokeAsync(string directory)
    {
        if(captureEnabled||Store.Reconciliations().Count!=0)throw new InvalidOperationException("Fresh synthetic reconciliation workspace required");
        await SaveCurrentReconciliationAsync();var saved=Store.Reconciliations().Single();
        if(!Store.ReconciliationMatchesCurrent(saved))throw new InvalidOperationException("Reconciliation UI saved wrong scope");
        await SaveCurrentReconciliationAsync();if(Store.Reconciliations().Count!=1)throw new InvalidOperationException("Unchanged report duplicated");
        File.WriteAllBytes(Path.Combine(directory,"reconciliation-synthetic.xlsx"),saved.Workbook());
        DialogPresentation.Capture=async dialog=>await CaptureElementAsync(DialogSurface(dialog),directory,"reconciliation-dialog.png");
        try{await ShowReconciliationsAsync();}finally{DialogPresentation.Capture=null;}
        if(Store.Reconciliations().Count!=1)throw new InvalidOperationException("Cancelled reconciliation dialog changed reports");
        Store.DeleteReconciliation(saved.Id,saved.Digest);
        return new{LocalSave=true,Deduplicated=true,Excel=true,CancelDoesNotDelete=true,RealWeChatRead=false};
    }
    private async void OpenReconciliationsClick(object sender,RoutedEventArgs e)
    {
        try{await ShowReconciliationsAsync();}catch(Exception ex){Show("读取对账快照失败："+MessageAssistant.Receiving.MonitoringError.Describe(ex),true);}
    }
    private async Task ShowReconciliationsAsync()
    {
        var rows=await Task.Run(Store.Reconciliations);
        if(rows.Count==0){Show("尚未保存对账快照。可按天选择时间，再从更多菜单保存。");return;}
        var list=new ListView{ItemsSource=rows.Select(x=>x.Heading).ToArray(),SelectedIndex=0,MaxHeight=250,SelectionMode=ListViewSelectionMode.Single};
        var detail=new TextBlock{TextWrapping=TextWrapping.Wrap};var compareResult=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var compare=new Button{Content="与当前记录核对"};
        ReconciliationSnapshot Selected()=>rows[Math.Max(0,list.SelectedIndex)];
        void Refresh(){var value=Selected();detail.Text=$"号码 {NumberBoardCsv.Money(value.NumberAmount)}元 · 尾组 {NumberBoardCsv.Money(value.TailAmount)}元 · 计入 {value.Included}条 · 未计入 {value.Excluded}条\n"+(value.Filter.Window is null?"全部时间":OverviewTime.Describe(value.Filter.Window))+"\n固定汇总不随原消息修改或范围删除重算；不含原文副本。清空全部数据会删除快照。";compareResult.Text="";}
        list.SelectionChanged+=(_,_)=>Refresh();Refresh();
        compare.Click+=async(_,_)=>{var selected=Selected();compare.IsEnabled=false;try{bool same=await Task.Run(()=>Store.ReconciliationMatchesCurrent(selected));if(Selected().Id==selected.Id)compareResult.Text=same?"与当前记录及修订一致。":"当前记录、修订或汇总已变化；保存的快照保持原值。";}catch(Exception ex){compareResult.Text=MessageAssistant.Receiving.MonitoringError.Describe(ex);}finally{compare.IsEnabled=true;}};
        var panel=new StackPanel{Spacing=14,Width=620};panel.Children.Add(list);panel.Children.Add(detail);panel.Children.Add(compare);panel.Children.Add(compareResult);
        var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="本地对账快照",Content=panel,PrimaryButtonText="导出快照 Excel",SecondaryButtonText="删除此快照",CloseButtonText="关闭"};
        var answer=await DialogPresentation.ShowAsync(dialog);var chosen=Selected();
        if(answer==ContentDialogResult.Primary){var bytes=chosen.Workbook();var file=await Picker("对账快照", ".xlsx","Excel对账快照").PickSaveFileAsync();if(file!=null){await FileIO.WriteBytesAsync(file,bytes);Show("已导出固定快照汇总；原始明细请使用总览的导出Excel。");}}
        else if(answer==ContentDialogResult.Secondary){
            var confirm=new ContentDialog{XamlRoot=Root.XamlRoot,Title="删除这份对账快照？",Content=chosen.Heading+"\n原消息和其他快照保留；此操作无法撤销。",PrimaryButtonText="删除快照",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
            if(await DialogPresentation.ShowAsync(confirm)==ContentDialogResult.Primary){Store.DeleteReconciliation(chosen.Id,chosen.Digest);Show("已删除所选快照，原消息保留。");}
        }
    }
}
