using System.Text.Json;
using MessageAssistant.Core;
using MessageAssistant.Storage;
using Microsoft.UI.Xaml;

namespace MessageAssistant;

public partial class App : Application
{
    private MainWindow? _window;
    private FileStream? _workspaceLease;
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var arguments = Environment.GetCommandLineArgs();
        int liveIndex=Array.IndexOf(arguments,"--receive-live-dir");
        string? live=liveIndex>=0&&liveIndex+1<arguments.Length?Path.GetFullPath(arguments[liveIndex+1]):null;
        int index = Array.IndexOf(arguments, "--smoke-dir");
        int nativeSmokeIndex=Array.IndexOf(arguments,"--native-workflow-smoke-dir");
        bool nativeSmoke=nativeSmokeIndex>=0&&nativeSmokeIndex+1<arguments.Length;
        int dataSmokeIndex=Array.IndexOf(arguments,"--data-workflow-smoke-dir");
        bool dataSmoke=dataSmokeIndex>=0&&dataSmokeIndex+1<arguments.Length;
        int auditSmokeIndex=Array.IndexOf(arguments,"--audit-workflow-smoke-dir");
        bool auditSmoke=auditSmokeIndex>=0&&auditSmokeIndex+1<arguments.Length;
        int monitorIndex=Array.IndexOf(arguments,"--monitor-smoke-dir");
        bool monitorSmoke=monitorIndex>=0&&monitorIndex+1<arguments.Length;
        int captureIndex = Array.IndexOf(arguments, "--capture-dir");
        int receiveIndex=Array.IndexOf(arguments,"--receive-smoke-dir");
        bool receiveSmoke=receiveIndex>=0&&receiveIndex+1<arguments.Length;
        bool capture = captureIndex >= 0 && captureIndex + 1 < arguments.Length;
        string? smoke = auditSmoke?Path.GetFullPath(arguments[auditSmokeIndex+1]):dataSmoke?Path.GetFullPath(arguments[dataSmokeIndex+1]):nativeSmoke?Path.GetFullPath(arguments[nativeSmokeIndex+1]):monitorSmoke?Path.GetFullPath(arguments[monitorIndex+1]):receiveSmoke ? Path.GetFullPath(arguments[receiveIndex+1]) : capture ? Path.GetFullPath(arguments[captureIndex + 1]) : index >= 0 && index + 1 < arguments.Length ? Path.GetFullPath(arguments[index + 1]) : null;
        string data = smoke ?? live ?? WorkspaceLocation.Resolve(AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), arguments.Contains("--portable"));
        try
        {
            if ((smoke is not null||live is not null) && File.Exists(Path.Combine(data, "messages.db"))) throw new InvalidOperationException("Diagnostic directory must contain no existing messages.db.");
            _workspaceLease = WorkspaceLocation.Acquire(data);
            _window = new MainWindow(data,enableLiveReceiver:smoke is null&&live is null);
            _window.Activate();
            _window.Closed += (_, _) => { _workspaceLease?.Dispose(); _workspaceLease = null; };
            int directoryIndex=Array.IndexOf(arguments,"--group-directory-cache");
            if(directoryIndex>=0&&directoryIndex+1<arguments.Length)_window.ShowMonitorDirectory(Path.GetFullPath(arguments[directoryIndex+1]));
            else if(arguments.Contains("--open-monitors"))_window.ShowMonitorDirectory(null);
            if(live is not null)_window.PrepareLivePreview(live);
            if (smoke is not null)
            {
                _window.DispatcherQueue.TryEnqueue(async () =>
                {
                    int code = 0;
                    object report;
                    try
                    {
                        if(auditSmoke)report=await _window.RunAuditWorkflowSmokeAsync(data);
                        else if(dataSmoke)report=await _window.RunDataWorkflowSmokeAsync(data);
                        else if(nativeSmoke)report=await _window.RunNativeWorkflowSmokeAsync(data);
                        else if(monitorSmoke) report=await _window.RunMonitorSmokeAsync(data);
                        else if(receiveSmoke) report=await _window.RunReceiveSmokeAsync(data);
                        else if (capture) { await _window.CapturePreviewAsync(data); report = new { Success = true, Capture = true, SyntheticOnly = true }; }
                        else report = await _window.RunWorkflowWithOverviewSmokeAsync();
                    }
                    catch (Exception ex) { code = 1; report = new { Success = false, Error = ex.Message, SyntheticOnly = true }; }
                    File.WriteAllText(Path.Combine(data, "ui-workflow-smoke.json"), JsonSerializer.Serialize(report, AssistantJson.Options));
                    Environment.ExitCode = code;
                    Exit();
                });
            }
        }
        catch (Exception ex)
        {
            if (smoke is not null)
            {
                Directory.CreateDirectory(data);
                File.WriteAllText(Path.Combine(data, "ui-workflow-smoke.json"), JsonSerializer.Serialize(new { Success = false, Error = ex.Message }, AssistantJson.Options));
            }
            else
            {
                _workspaceLease?.Dispose(); _workspaceLease = null;
                _window = new MainWindow(null, ex is InvalidOperationException ? ex.Message : "本地数据库无法打开，请检查数据目录。错误码：0x" + ex.HResult.ToString("X8"), enableLiveReceiver:false);
                _window.Activate();
                return;
            }
            Environment.ExitCode = 1;
            Exit();
        }
    }
}
