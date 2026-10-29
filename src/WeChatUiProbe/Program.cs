using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;

namespace WeChatUiProbe;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--check-main-group")
        {
            try
            {
                var binding = UiCapture.FindWindow(args[1], CaptureMode.MainWindow, CancellationToken.None);
                Console.WriteLine(JsonSerializer.Serialize(new { MainGroupHeaderVerified = true,
                    binding.ProcessId, ChatTextRead = false, LiveMonitoringVerified = false }));
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { MainGroupHeaderVerified = false,
                    ErrorCode = $"0x{ex.HResult:X8}", ChatTextRead = false, LiveMonitoringVerified = false }));
                return 4;
            }
        }
        if (args.Length == 0 || args.SequenceEqual(new[] { "--ui" }))
            return new System.Windows.Application().Run(new ProbeWindow());
        if (args.SequenceEqual(new[] { "--ui-smoke" }))
        {
            var application = new System.Windows.Application();
            var window = new ProbeWindow();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) => { timer.Stop(); window.Close(); };
            window.Loaded += (_, _) => timer.Start();
            var result = application.Run(window);
            Console.WriteLine("UI startup/close passed; no consent granted, no WeChat text read.");
            return result;
        }
        // Explicit metadata-only mode. No AutomationElement.Name/Value/TextPattern reads.
        if (!args.SequenceEqual(new[] { "--metadata" }))
        {
            Console.Error.WriteLine("Use --ui, --metadata, or --ui-smoke.");
            return 2;
        }
        var processes = Process.GetProcessesByName("Weixin");
        var ids = processes.Select(p => p.Id).ToHashSet();
        var windows = new List<object>();
        EnumWindows((handle, parameter) =>
        {
            GetWindowThreadProcessId(handle, out var processId);
            if (!ids.Contains((int)processId) || !IsWindowVisible(handle)) return true;
            var nodes = new List<object>();
            var errors = new List<string>();
            var messageLists = 0;
            var truncated = false;
            try
            {
                var root = AutomationElement.FromHandle(handle);
                var queue = new Queue<(AutomationElement Node, int Depth)>();
                queue.Enqueue((root, 0));
                var timer = Stopwatch.StartNew();
                while (queue.Count > 0)
                {
                    if (nodes.Count >= 2000 || timer.Elapsed > TimeSpan.FromSeconds(8))
                    { truncated = true; break; }
                    var (node, depth) = queue.Dequeue();
                    try
                    {
                        var current = node.Current;
                        var knownMessageList = current.AutomationId == "chat_message_list";
                        if (knownMessageList) messageLists++;
                        nodes.Add(new { Depth = depth, Type = current.ControlType.ProgrammaticName,
                            Class = current.ClassName, IsKnownMessageList = knownMessageList,
                            HasTextPattern = node.TryGetCurrentPattern(TextPattern.Pattern, out _),
                            HasValuePattern = node.TryGetCurrentPattern(ValuePattern.Pattern, out _) });
                        if (depth >= 32) { truncated = true; continue; }
                        var child = TreeWalker.RawViewWalker.GetFirstChild(node);
                        var count = 0;
                        while (child != null && count++ < 100)
                        {
                            queue.Enqueue((child, depth + 1));
                            child = TreeWalker.RawViewWalker.GetNextSibling(child);
                        }
                        if (child != null) truncated = true;
                    }
                    catch (Exception ex) { errors.Add($"0x{ex.HResult:X8}"); }
                }
            }
            catch (Exception ex) { errors.Add($"0x{ex.HResult:X8}"); }
            windows.Add(new { ProcessId = processId, Handle = handle.ToInt64(),
                KnownMessageLists = messageLists, Truncated = truncated, Nodes = nodes, Errors = errors });
            return true;
        }, IntPtr.Zero);
        var versions = processes.Select(p =>
        {
            try { return FileVersionInfo.GetVersionInfo(p.MainModule!.FileName).FileVersion; }
            catch { return "unknown"; }
        }).Distinct().ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new { Mode = "MetadataOnly", Timestamp = DateTimeOffset.Now,
            WeChatVersions = versions, ChatTextRead = false, MessageMonitoringVerified = false,
            Windows = windows }, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var p in processes) p.Dispose();
        return windows.Count > 0 ? 0 : 3;
    }

    private delegate bool EnumWindowsCallback(IntPtr handle, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr handle);
}
