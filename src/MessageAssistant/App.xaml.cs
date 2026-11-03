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
    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var arguments = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(arguments, "--paste-workflow-smoke-dir");
        bool smoke = index >= 0 && index + 1 < arguments.Length;
        string data = smoke ? Path.GetFullPath(arguments[index + 1]) : Path.Combine(
            WorkspaceLocation.Resolve(AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), arguments.Contains("--portable")), "manual-entry");
        try
        {
            if (smoke && Directory.Exists(data)) throw new InvalidOperationException("Manual workflow test requires a new isolated directory.");
            _workspaceLease = WorkspaceLocation.Acquire(data);
            _window = new MainWindow(data);
            _window.Closed += (_, _) => { _workspaceLease?.Dispose(); _workspaceLease = null; };
            _window.Activate();
            await _window.InitializeManualDashboardAsync();
            if (smoke)
            {
                object report;
                try { report = await _window.RunPasteWorkflowSmokeAsync(data); }
                catch (Exception ex) { Environment.ExitCode = 1; report = new { Success = false, Error = ex.Message, Stack = ex.StackTrace, SyntheticOnly = true }; }
                File.WriteAllText(Path.Combine(data, "ui-workflow-smoke.json"), JsonSerializer.Serialize(report, AssistantJson.Options));
                Exit();
            }
        }
        catch (Exception ex)
        {
            _workspaceLease?.Dispose(); _workspaceLease = null;
            if (smoke) { Environment.ExitCode = 1; Exit(); return; }
            _window = new MainWindow(null, ex is InvalidOperationException ? ex.Message : "本地数据库无法打开，请检查数据目录。错误码：0x" + ex.HResult.ToString("X8"));
            _window.Activate();
        }
    }
}