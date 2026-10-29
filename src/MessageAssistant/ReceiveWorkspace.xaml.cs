using MessageAssistant.Core;
using MessageAssistant.Receiving;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace MessageAssistant;
public sealed partial class ReceiveWorkspace : UserControl
{
    private readonly ReceiveSession session=new();
    private ReceiveLease? lease;
    private ReceivedObservation? selected;
    private CancellationTokenSource? running;
    private bool refreshing;
    private PreviewControl? liveControl;
    private bool livePaused;
    private string? diagnosticDirectory;
    private bool realProbeInstalled;
    private PreviewReport? lastSuccessfulReport;
    private long launchGeneration;
    private bool continuousReceiverBusy;
    public void SetContinuousReceiverBusy(bool busy){continuousReceiverBusy=busy;SetBusy(running!=null);}
    public ReceiveWorkspace(){InitializeComponent();IdentityPanel.RunningChanged+=()=>SetBusy(running!=null);}
    private void SetBusy(bool busy) { InspectButton.IsEnabled=DemoButton.IsEnabled=!busy&&!IdentityPanel.IsRunning&&!continuousReceiverBusy;LiveStartButton.IsEnabled=!busy&&!realProbeInstalled&&!IdentityPanel.IsRunning&&!continuousReceiverBusy;BusyRing.IsActive=busy;BusyRing.Visibility=busy?Visibility.Visible:Visibility.Collapsed;IdentityPanel.SetLegacyBusy(busy||continuousReceiverBusy); }
    public void ConfigureLiveDiagnostic(string directory) {diagnosticDirectory=directory;IdentityPanel.ConfigureDiagnostic(directory);WriteMetadata("WaitingForConsent");}
    private void WriteMetadata(string stage,PreviewReport? report=null)
    {
        if(diagnosticDirectory is null)return;
        // Deliberately exclude raw text, recognized fields and sender names from diagnostic artifacts.
        if(report?.Started==true)lastSuccessfulReport=report;
        var all=session.Snapshot();var value=new {At=DateTimeOffset.Now,Stage=stage,Observations=all.Length,
            Recognized=all.Count(x=>x.Result.IsRecognized),Unclassified=all.Count(x=>!x.Result.IsRecognized),
            Missing=session.MissingObservations,Report=report,LastStartedReport=lastSuccessfulReport,AutomaticAccountingEnabled=false};
        string json=System.Text.Json.JsonSerializer.Serialize(value);
        System.IO.File.AppendAllText(System.IO.Path.Combine(diagnosticDirectory,"target-preview-events.jsonl"),json+Environment.NewLine);
        System.IO.File.WriteAllText(System.IO.Path.Combine(diagnosticDirectory,"target-preview-status.json"),json);
    }
    private async void LiveStartClick(object sender,RoutedEventArgs e)
    {
        if(running!=null||IdentityPanel.IsRunning)return;
        if(IdentityPanel.HasRecords){LiveStatus.Text="身份验收结果仍保留，请先核对并在对应区域明确清空。";return;}
        if(session.Snapshot().Any(x=>x.Origin==ReceiptOrigin.NativeResearch)){LiveStatus.Text="本轮真实观察仍保留，已阻止重新启动清空。请先核对并保留需要的内容，再明确清空。";WriteMetadata("StartBlockedExistingRecords");return;}
        if(LiveConsent.IsChecked!=true){LiveStatus.Text="请先核对候选群ID并勾选本次授权。";WriteMetadata("ConsentRequired");return;}
        long requested=++launchGeneration;int pid;SetBusy(true);
        try {pid=await Task.Run(()=>{
            var found=new List<int>();foreach(var process in System.Diagnostics.Process.GetProcessesByName("Weixin"))using(process){var modules=process.Modules.Cast<System.Diagnostics.ProcessModule>().ToArray();
                if(!modules.Any(x=>x.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase)))continue;
                if(modules.Any(x=>x.ModuleName.Equals("NativeGroupReceiver.dll",StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("微信仍映射上轮探针，请先重启微信；现有暂存保持不变。");found.Add(process.Id);}
            if(found.Count!=1)throw new InvalidOperationException("需要唯一已登录的微信测试进程。");return found[0];});}
        catch(Exception ex){LiveStatus.Text=ex is InvalidOperationException?ex.Message:$"启动预检失败（0x{ex.HResult:X8}）。";WriteMetadata("StartPreflightBlocked");SetBusy(false);return;}
        if(requested!=launchGeneration||LiveConsent.IsChecked!=true){SetBusy(false);return;}
        Shutdown();running=new();var thisRun=running;liveControl=new();var control=liveControl;livePaused=false;
        var current=session.Authorize(TargetPreviewProfile.RoomId,TargetPreviewProfile.GroupName,true,ReceiptOrigin.NativeResearch);lease=current;
        SetBusy(true);RefreshLists();SourceStatus.Text="来源：本人授权的测试群正文实验；观察时间不是微信发送时间。";LiveStatus.Text="正在核对版本、签名、指纹和当前入口，尚未开始发送测试消息。";
        try {
            if(!session.IsCurrent(current)||thisRun.IsCancellationRequested)return;
            var result=await NativePreviewRunner.RunAsync(AppContext.BaseDirectory,pid,session,()=>lease,control,notice=>{
                if(running!=thisRun)return;
                if(notice.Kind=="Receipt"){RefreshLists(selected?.Sequence);ReceiveStatus.Text=$"本轮已暂存 {session.Snapshot().Length} 次真实正文观察；独立消息数尚待核对。";}
                else LiveStatus.Text=notice.Description;
                if(notice.Kind=="Started"){realProbeInstalled=true;LivePauseButton.IsEnabled=LiveStopButton.IsEnabled=true;ReceiveStatus.Text="测试群正文观察已开始，等待消息。";SourceNotice.Title="测试群正文限时实验 · 完整性尚待验证";SourceNotice.Message="真实文字只在本页内存中暂存；独立消息身份、免打扰及长时间收取尚未通过验收。";}
                WriteMetadata(notice.Kind);
            },thisRun.Token);
            if(running!=thisRun)return;
            if(lease!=null)lease=session.Resume(lease); // End capture, retain review; invalidate any stale child frames.
            RefreshLists();
            LiveStatus.Text=!result.Started ? LiveStatus.Text+" 未开始正文读取。" : result.ExitCode==0&&result.EntryRestored&&result.Drained ?
                $"观察已结束：调用 {result.Calls}、正文尝试 {result.BodyReadAttempts}、发布 {result.Published}；无效 {result.Invalid}、锁竞争丢弃 {result.Dropped}。入口恢复且观察已排空。请人工核对；金额累计关闭。" :
                "实验未完成或恢复未全部确认，请保留当前状态核查；不要直接重复注入。";
            WriteMetadata("Completed",result);
        }catch(OperationCanceledException){if(running==thisRun){LiveStatus.Text="本次读取已撤销；若未收到恢复确认，需要核对后再试。";WriteMetadata("Cancelled");}}
        catch(Exception ex){if(running==thisRun){LiveStatus.Text=ex is InvalidOperationException or InvalidDataException?ex.Message:$"正文实验失败（0x{ex.HResult:X8}）。";WriteMetadata("Failed");}}
        finally {thisRun.Dispose();if(running==thisRun){running=null;liveControl=null;LivePauseButton.IsEnabled=LiveResumeButton.IsEnabled=LiveStopButton.IsEnabled=false;SetBusy(false);}}
    }
    private void LivePauseClick(object sender,RoutedEventArgs e)
    {
        if(liveControl is null||lease is null||livePaused)return;
        session.Pause();liveControl.Pause();livePaused=true;LivePauseButton.IsEnabled=false;LiveResumeButton.IsEnabled=true;
        LiveStatus.Text="本地已暂停，正在请求原生暂停；迟到观察会被丢弃。暂停期间不补采。";WriteMetadata("PauseRequested");
    }
    private void LiveResumeClick(object sender,RoutedEventArgs e)
    {
        if(liveControl is null||lease is null||!livePaused)return;
        lease=session.Resume(lease);liveControl.Resume(lease.Epoch);livePaused=false;LiveResumeButton.IsEnabled=false;LivePauseButton.IsEnabled=true;WriteMetadata("ResumeRequested");
    }
    private void LiveStopClick(object sender,RoutedEventArgs e) {liveControl?.Stop();LiveStatus.Text="正在结束读取并核对入口恢复；当前记录保留供人工抽查。";}
    private void LiveConsentUnchecked(object sender,RoutedEventArgs e) {if(liveControl!=null){Shutdown();RefreshLists();LiveStatus.Text="授权已撤销，正文暂存清空。";WriteMetadata("ConsentRevoked");}}
    private async void InspectClick(object sender,RoutedEventArgs e)
    {
        SetBusy(true);
        try { var result=await Task.Run(ClientPreflight.Inspect);SourceStatus.Text=result.Description;ReceiveStatus.Text=$"元数据读取错误：{result.MetadataErrors}。真实消息读取仍未启用。"; }
        catch(Exception ex) { ReceiveStatus.Text=$"版本检查失败（0x{ex.HResult:X8}）。"; }
        finally { SetBusy(false); }
    }
    private async void DemoClick(object sender,RoutedEventArgs e)=>await RunDemoAsync();
    private async Task RunDemoAsync()
    {
        if(IdentityPanel.IsRunning||IdentityPanel.HasRecords){ReceiveStatus.Text="身份验收正在运行或仍保留结果，请先停止、核对并明确清空。";return;}
        if(session.Snapshot().Any(x=>x.Origin==ReceiptOrigin.NativeResearch)){ReceiveStatus.Text="真实观察仍保留，请先人工核对或明确清空，再运行合成实验。";return;}
        Shutdown();running=new();var thisRun=running;
        var current=session.Authorize("synthetic@chatroom","原生合成测试群",true,ReceiptOrigin.SyntheticNativeLab);lease=current;
        SetBusy(true);SourceStatus.Text="来源：原生合成实验；不连接微信。";ReceiveStatus.Text="正在运行自写原生宿主并检查恢复结果。";
        try {
            var bytes=await NativeLabRunner.RunAsync(AppContext.BaseDirectory,Path.Combine(Path.GetTempPath(),"PersonalMessageAssistant","NativeSynthetic"),thisRun.Token);
            if(!session.IsCurrent(current)) return;
            NativeSnapshotReader.ReadSyntheticFixture(bytes,session,current,DateTimeOffset.Now);RefreshLists();
            ReceiveStatus.Text=$"原生自检通过。合成实验故意覆盖缓冲区，序号缺口 {session.MissingObservations}；这是模拟的容量测试，不是真实微信遗漏率。";
        }
        catch(Exception ex) { if(lease==current) ReceiveStatus.Text=ex is InvalidOperationException or InvalidDataException ? ex.Message : $"原生实验失败（0x{ex.HResult:X8}）。"; }
        finally { thisRun.Dispose();if(running==thisRun) { running=null;SetBusy(false); } }
    }
    private void RefreshLists(ulong? selectedSequence=null)
    {
        refreshing=true;var all=session.Snapshot();
        KnownList.ItemsSource=all.Where(x=>x.Result.IsRecognized).ToArray();UnknownList.ItemsSource=all.Where(x=>!x.Result.IsRecognized).ToArray();
        TotalCount.Text=all.Length.ToString();KnownCount.Text=all.Count(x=>x.Result.IsRecognized).ToString();UnknownCount.Text=all.Count(x=>!x.Result.IsRecognized).ToString();
        GapNotice.IsOpen=session.MissingObservations>0;
        GapNotice.Message=all.All(x=>x.Origin==ReceiptOrigin.SyntheticNativeLab) ? $"本次合成容量样例包含 {session.MissingObservations} 条观察缺口，用于验证缺口能被发现；真实收取完整性尚未测试。" : $"发现 {session.MissingObservations} 条观察缺口，请核对消息；这些记录不具备自动累计资格。";
        refreshing=false;
        var focus=all.FirstOrDefault(x=>x.Sequence==selectedSequence)??all.FirstOrDefault();if(focus!=null) ShowSelected(focus);
        else { selected=null;OriginalText.Text=SelectedFields.Text=SelectedSource.Text="";CategoryInput.Text=NumbersInput.Text=AmountInput.Text=""; }
    }
    private void ReceiptSelected(object sender,SelectionChangedEventArgs e) { if(!refreshing&&((ListView)sender).SelectedItem is ReceivedObservation observation) ShowSelected(observation); }
    private void ShowSelected(ReceivedObservation observation)
    {
        selected=observation;OriginalText.Text=observation.RawText;SelectedFields.Text=observation.Fields;SelectedSource.Text=observation.Metadata;
        ReceiptTabs.SelectedIndex=observation.Result.IsRecognized?0:1;
        CategoryInput.Text=observation.Result.Category??"";
        NumbersInput.Text=string.Join(" ",observation.Result.Items.Where(x=>x.Kind==TargetKind.Number).Select(x=>x.Number));
        AmountInput.Text=observation.Result.Items.Select(x=>x.Amount).Distinct().Count()==1 ? observation.Result.Items[0].Amount.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
    }
    private void ReviewClick(object sender,RoutedEventArgs e)
    {
        if(lease is null||selected is null) { ReceiveStatus.Text="请先选择一条暂存观察。";return; }
        try {
            var status=((Button)sender).Tag?.ToString() switch { "confirm"=>ReviewStatus.Confirmed,"correct"=>ReviewStatus.Corrected,_=>ReviewStatus.Returned };
            var after=session.Review(lease,selected.Sequence,status,CategoryInput.Text,NumbersInput.Text,AmountInput.Text);RefreshLists(after.Sequence);
            ReceiveStatus.Text="人工复核已更新；原文和原自动结果保留，仍未计入金额总览。";
        } catch(Exception ex) { ReceiveStatus.Text=ex is InvalidOperationException or ArgumentException ? ex.Message : $"复核失败（0x{ex.HResult:X8}）。"; }
    }
    private async void ClearClick(object sender,RoutedEventArgs e) {if(session.Snapshot().Length>0||IdentityPanel.HasRecords||IdentityPanel.IsRunning){var confirmation=new ContentDialog{XamlRoot=XamlRoot,Title="清空本轮暂存？",Content="将停止读取并清空当前观察与人工复核。请先保留需要的内容；此操作不可撤销。",PrimaryButtonText="清空",CloseButtonText="保留",DefaultButton=ContentDialogButton.Close};if(await confirmation.ShowAsync()!=ContentDialogResult.Primary)return;} Shutdown();RefreshLists();SetBusy(false);ReceiveStatus.Text="暂存和本次授权已清空。"; }
    private void ChecklistClick(object sender,RoutedEventArgs e)
    {
        var acceptance=new ReceiveAcceptance();
        var text=string.Join("\r\n\r\n",Enum.GetValues<ReceiveScenario>().Select(s=>$"【{s}】\r\n"+string.Join("\r\n",acceptance.TestMessages(s))));
        var package=new DataPackage();package.SetText(text);Clipboard.SetContent(package);
        AcceptanceStatus.Text=$"已复制本次清单 {acceptance.RunId}。需真实接入后分三轮对照，目前尚未开始。";
    }
    public void Shutdown() {++launchGeneration;IdentityPanel.Shutdown();liveControl?.Stop();running?.Cancel();session.Revoke();lease=null;selected=null;}
    public void ShowUnknownPreview() { var observation=session.Snapshot().FirstOrDefault(x=>!x.Result.IsRecognized);if(observation!=null)ShowSelected(observation); }
    public async Task<object> RunSyntheticSmokeAsync()
    {
        await RunDemoAsync();
        var all=session.Snapshot();
        if(all.Length!=32||all.Count(x=>x.Result.IsRecognized)!=30||all.Count(x=>!x.Result.IsRecognized)!=2||lease is null)
            throw new InvalidOperationException("接收页原生合成演示结果不完整："+ReceiveStatus.Text);
        if(all.Any(x=>x.Origin!=ReceiptOrigin.SyntheticNativeLab||x.AutomaticAccountingEligible)||session.MissingObservations!=12)
            throw new InvalidOperationException("接收页来源/缺口/金额隔离不一致。");
        var original=all.First(x=>x.RawText=="50/20");ShowSelected(original);
        CategoryInput.Text="人工号码";NumbersInput.Text="07 19";AmountInput.Text="30";
        ReviewClick(new Button{Tag="correct"},new RoutedEventArgs());
        var corrected=session.Snapshot().Single(x=>x.Sequence==original.Sequence);
        if(!corrected.Result.IsRecognized||corrected.Automatic.IsRecognized||corrected.RawText!=original.RawText)
            throw new InvalidOperationException("人工纠正覆盖了原始结果。");
        ReviewClick(new Button{Tag="return"},new RoutedEventArgs());
        ShowSelected(session.Snapshot().First(x=>x.Result.IsRecognized));
        return new {Success=true,NativeSyntheticObserved=44,Buffered=32,Recognized=30,Unclassified=2,SequenceGap=12,ReviewRoundTrip=true,IdentityValidation=IdentityPanel.RunSyntheticSmoke(),RealWeChatReceptionVerified=false,AutomaticAccountingEnabled=false};
    }
}
