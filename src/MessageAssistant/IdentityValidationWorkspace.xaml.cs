using System.Diagnostics;
using MessageAssistant.Receiving;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MessageAssistant;
public sealed partial class IdentityValidationWorkspace:UserControl
{
    private IdentityPreviewSession? session;
    private IdentityPreviewControl? control;
    private CancellationTokenSource? running;
    private long generation;
    private bool legacyBusy;
    private string? diagnosticDirectory;
    public void ConfigureDiagnostic(string directory){diagnosticDirectory=directory;WriteDiagnostic("WaitingForConsent");}
    private void WriteDiagnostic(string stage,IdentityPreviewSummary? summary=null){if(diagnosticDirectory is null)return;var rows=session?.Snapshot()??[];var value=new{At=DateTimeOffset.Now,Stage=stage,Observations=rows.Length,Recognized=rows.Count(x=>x.Result.IsRecognized),Unclassified=rows.Count(x=>!x.Result.IsRecognized),Duplicates=session?.Duplicates??0,Summary=summary,DatabaseWritten=false,MoneyEnabled=false};string json=System.Text.Json.JsonSerializer.Serialize(value);File.AppendAllText(Path.Combine(diagnosticDirectory,"identity-validation-events.jsonl"),json+Environment.NewLine);File.WriteAllText(Path.Combine(diagnosticDirectory,"identity-validation-status.json"),json);}
    public bool IsRunning=>running!=null;
    public bool HasRecords=>session?.Snapshot().Length>0;
    public event Action? RunningChanged;
    public IdentityValidationWorkspace()=>InitializeComponent();
    public void SetLegacyBusy(bool busy){legacyBusy=busy;UpdateButtons();}
    private void UpdateButtons(){StartButton.IsEnabled=!IsRunning&&!legacyBusy;StopButton.IsEnabled=IsRunning;ClearButton.IsEnabled=!IsRunning;}
    private async void StartClick(object sender,RoutedEventArgs e)
    {
        if(IsRunning||legacyBusy)return;
        if(ConsentBox.IsChecked!=true){StatusText.Text="请先核对测试群并勾选本轮授权。";WriteDiagnostic("ConsentRequired");return;}
        if(session?.Snapshot().Length>0){StatusText.Text="上轮结果仍保留，请先抽查并明确清空，再开始新一轮。";return;}
        long current=++generation;running=new();var thisRun=running;control=new();var thisControl=control;
        StatusText.Text="正在核对微信进程、版本与组件；请先不要发消息。";UpdateButtons();RunningChanged?.Invoke();
        try{
            int pid=await Task.Run(()=>{var pids=new List<int>();foreach(var process in Process.GetProcessesByName("Weixin"))using(process){if(process.Modules.Cast<ProcessModule>().Any(m=>m.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase)))pids.Add(process.Id);}if(pids.Count!=1)throw new InvalidOperationException("需要唯一正在运行的微信主进程。");return pids[0];});
            if(current!=generation||ConsentBox.IsChecked!=true)return;
            await IdentityPreviewRunner.RunAsync(Path.Combine(AppContext.BaseDirectory,"identity-validation"),pid,true,thisControl,notice=>{
                if(current!=generation)return;
                if(notice.Session!=null)session=notice.Session;
                StatusText.Text=notice.Status;Refresh();WriteDiagnostic(notice.Stage,notice.Summary);
            },thisRun.Token);
        }catch(OperationCanceledException){if(current==generation)StatusText.Text="本轮已撤销，未取得完整恢复确认，请核对后再试。";}
        catch(Exception ex){if(current==generation){StatusText.Text=ex is InvalidOperationException or InvalidDataException?ex.Message:$"验收未完成（0x{ex.HResult:X8}），原文不会写入调试日志。";WriteDiagnostic("Failed");}}
        finally{thisRun.Dispose();if(running==thisRun){running=null;control=null;UpdateButtons();RunningChanged?.Invoke();}}
    }
    private void Refresh(){var selected=(Rows.SelectedItem as IdentityPreviewObservation)?.Frame.ServerId;var rows=session?.Snapshot()??[];Rows.ItemsSource=rows;CountText.Text=$"唯一消息 {rows.Length} · 已识别 {rows.Count(x=>x.Result.IsRecognized)} · 未归类 {rows.Count(x=>!x.Result.IsRecognized)} · 重复投递 {session?.Duplicates??0}";Rows.SelectedItem=rows.FirstOrDefault(x=>x.Frame.ServerId==selected)??rows.FirstOrDefault();if(rows.Length==0){RawText.Text="";FieldsText.Text="选择消息查看识别字段。";}}
    private void RowSelected(object sender,SelectionChangedEventArgs e){if(Rows.SelectedItem is IdentityPreviewObservation row){RawText.Text=row.RawText;FieldsText.Text=row.Metadata+Environment.NewLine+row.Fields;}}
    private void StopClick(object sender,RoutedEventArgs e){control?.Stop();StatusText.Text="正在停止并排空已到达消息，核对入口恢复；本轮结果保留。";}
    private void ConsentUnchecked(object sender,RoutedEventArgs e){if(IsRunning){Shutdown();StatusText.Text="授权已撤销，正文已清空；正在结束原生读取。";}}
    private async void ClearClick(object sender,RoutedEventArgs e){if(IsRunning)return;if(session?.Snapshot().Length>0){var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="清空本轮验收？",Content="将清空暂存原文和身份信息，清空后无法恢复。",PrimaryButtonText="清空",CloseButtonText="保留",DefaultButton=ContentDialogButton.Close};if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;}session=null;ConsentBox.IsChecked=false;Refresh();StatusText.Text="本轮已清空，等待重新授权。";}
    public void Shutdown(){++generation;session?.Stop();control?.Stop();running?.Cancel();session=null;Refresh();WriteDiagnostic("Revoked");}
    public object RunSyntheticSmoke(){var guid=Guid.NewGuid();session=new(guid,TargetPreviewProfile.RoomId,1000);var now=DateTimeOffset.FromUnixTimeSeconds(1100);var first=new IdentityPreviewFrame(guid,1,TargetPreviewProfile.RoomId,1,123,1001,0x7bff,"07.19各20米");session.Accept(first,now);session.Accept(first with{Sequence=2},now);session.Accept(first with{Sequence=3,ServerId=124},now);session.Accept(first with{Sequence=4,ServerId=125,RawText="普通测试"},now);session.Stop();Refresh();StatusText.Text="合成界面自检：以下为模拟数据，未连接微信，未写数据库。";if(Rows.Items.Count!=3||session.Duplicates!=1||session.Snapshot().Count(x=>x.Result.IsRecognized)!=2||ConsentBox.IsChecked==true||IsRunning)throw new InvalidOperationException("身份验收界面合成自检未通过。");return new{SyntheticOnly=true,Unique=3,Duplicates=1,Recognized=2,Unclassified=1,DatabaseWritten=false};}
}
