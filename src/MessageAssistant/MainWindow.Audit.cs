using System.Text.Json;
using MessageAssistant.Core;
using Windows.Storage;

namespace MessageAssistant;
public sealed partial class MainWindow
{
    private async Task ExportAuditAsync(RecordAuditSnapshot snapshot,string extension)
    {
        try
        {
            RecordAuditExport.Validate(snapshot);
            byte[]? workbook = extension==".xlsx" ? await Task.Run(()=>RecordAuditExport.Workbook(snapshot)) : null;
            string? text=extension==".csv"?RecordAuditExport.Csv(snapshot):extension==".json"?JsonSerializer.Serialize(new{Version="0.10",snapshot.Filter,snapshot.SelectionLabel,snapshot.Counts,snapshot.GeneratedAt,Messages=snapshot.Records,snapshot.History},AssistantJson.Options):null;
            var file=await Picker("消息核对快照",extension,extension==".xlsx"?"Excel工作簿":extension==".csv"?"CSV安全文本":"JSON核对记录").PickSaveFileAsync();if(file is null)return;
            if(workbook is not null)await FileIO.WriteBytesAsync(file,workbook);else await FileIO.WriteTextAsync(file,text??throw new InvalidOperationException("导出格式无效。"));
            Show($"已导出固定快照的{snapshot.Records.Count}条记录；包含原文，请妥善保管。发送者线索仍未核验。");
        }
        catch(Exception ex){Show(ex is ArgumentException or InvalidOperationException?ex.Message:$"核对导出失败（0x{ex.HResult:X8}）。",true);}
    }
    public async Task<object> RunAuditWorkflowSmokeAsync(string directory)
    {
        if(!Root.IsLoaded){var ready=new TaskCompletionSource();Microsoft.UI.Xaml.RoutedEventHandler? loaded=null;loaded=(_,_)=>{Root.Loaded-=loaded;ready.TrySetResult();};Root.Loaded+=loaded;await ready.Task;}
        if(captureEnabled||Store.Stats().Total!=0)throw new InvalidOperationException("Audit smoke requires isolated empty data and no live receiving.");
        Service.Submit("会议通知：合成分类样本","合成核对范围",MessageOrigin.Synthetic);
        Service.Submit("普通合成原始记录","合成核对范围",MessageOrigin.Synthetic);
        var target=Store.SaveMonitor(new(ConversationKind.Group,"audit_fixture@chatroom","合成核对范围",MonitorPreference.Enabled),null);
        var now=DateTimeOffset.UtcNow;var session=Guid.NewGuid();Service.SubmitNative(new(session,target.TargetId,1,123,(uint)now.ToUnixTimeSeconds(),0x7bff,"wxid_synthetic:\n会议通知：合成来源线索",now),new(session,target.TargetId,1,now.ToUnixTimeSeconds()-1));
        SelectPage("audit");await Task.Delay(200);
        if(_page!="audit"||AuditPage.Visibility!=Microsoft.UI.Xaml.Visibility.Visible)throw new InvalidOperationException("Delayed sidebar selection replaced the audit child route");
        AuditPage.Configure(Store,new(null,"全部合成核对范围",IncludeSynthetic:true));
        var result=await AuditPage.RunSyntheticSmokeAsync();
        PageSubtitle.Text="合成核对验收：来源提示、复核、排除/恢复、过期修订和快照导出；未连接微信。";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380,1200));await Task.Delay(200);await CaptureRootAsync(directory,"audit-wide.png");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040,1200));await Task.Delay(200);await CaptureRootAsync(directory,"audit-compact.png");
        AuditPage.ShowDetailsForSmoke();await Task.Delay(200);await CaptureRootAsync(directory,"audit-details.png");
        var snapshot=Store.GetAuditSnapshot(new(null,"合成导出",IncludeSynthetic:true));
        await File.WriteAllBytesAsync(Path.Combine(directory,"synthetic-audit.xlsx"),RecordAuditExport.Workbook(snapshot));
        return new{Success=true,SyntheticOnly=true,LiveReceiverEnabled=captureEnabled,Audit=result,Schema=3,SenderIdentityVerified=false,RawRecordsPreserved=Store.Stats().Total};
    }
}
