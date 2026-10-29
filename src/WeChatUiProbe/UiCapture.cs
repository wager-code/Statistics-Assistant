using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace WeChatUiProbe;

internal sealed record UiItem(int[] RuntimeId, string ClassName, string Text);
internal enum CaptureMode { MainWindow, IndependentWindow }
internal sealed record WindowBinding(IntPtr Handle, int ProcessId, long StartTime, string Group, CaptureMode Mode);
internal sealed class ProbeBoundaryException(string message) : Exception(message);

internal static class UiCapture
{
    // Never activate, click, scroll, write to, or switch a WeChat conversation.
    public static WindowBinding FindExactIndependentWindow(string group, CancellationToken token)
        => FindWindow(group, CaptureMode.IndependentWindow, token);

    public static WindowBinding FindWindow(string group, CaptureMode mode, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(group) || group is "微信" or "WeChat" or "Weixin")
            throw new ProbeBoundaryException("请填写具体群名，不能把“微信”等应用名作为群名。");
        var matches = new List<WindowBinding>();
        EnumWindows((handle, parameter) =>
        {
            if (token.IsCancellationRequested) return false;
            try
            {
                if (!IsWindowVisible(handle)) return true;
                GetWindowThreadProcessId(handle, out var id);
                using var process = Process.GetProcessById((int)id);
                if (process.ProcessName != "Weixin") return true;
                var root = AutomationElement.FromHandle(handle);
                var isMain = root.Current.ClassName == "mmui::MainWindow";
                if (mode == CaptureMode.MainWindow)
                {
                    if (!isMain || !MainHeaderMatches(root, group, token)) return true;
                }
                else if (isMain || Title(handle) != group) return true;
                matches.Add(new(handle, process.Id, process.StartTime.ToUniversalTime().Ticks, group, mode));
            }
            catch { /* Inaccessible/disappearing windows are never candidates. */ }
            return true;
        }, IntPtr.Zero);
        token.ThrowIfCancellationRequested();
        if (matches.Count != 1)
            throw new ProbeBoundaryException(mode == CaptureMode.MainWindow
                ? "未确认唯一的目标群主窗口。请在微信主窗口点开指定群并保持可见；群标题必须完全匹配。不会读取其他聊天正文。"
                : "未找到唯一的同名微信独立窗口。请双击该群打开独立窗口并保持可见，或选择主窗口模式。");
        return matches[0];
    }

    public static List<UiItem> Read(WindowBinding binding, CancellationToken token)
    {
        Validate(binding, token);
        var root = AutomationElement.FromHandle(binding.Handle);
        // Searching checks only IDs/types. Text is read only inside this exact list.
        var lists = root.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, "chat_message_list"),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List)));
        token.ThrowIfCancellationRequested();
        if (lists.Count != 1) throw new ProbeBoundaryException("消息列表边界无法唯一确认，已停止读取。");
        Validate(binding, token);
        var list = lists[0];
        var children = list.FindAll(TreeScope.Children, Condition.TrueCondition);
        if (children.Count > 500) throw new ProbeBoundaryException("当前消息列表超过验证上限，已停止读取。");
        var rows = new List<UiItem>();
        foreach (AutomationElement child in children)
        {
            Validate(binding, token);
            if (child.Current.ProcessId != binding.ProcessId) throw new ProbeBoundaryException("消息控件来源不一致。");
            // Name is the UI accessibility label, not guaranteed full message content.
            var className = child.Current.ClassName;
            var id = child.GetRuntimeId();
            if (id == null || id.Length == 0) throw new ProbeBoundaryException("控件身份不可用，已停止读取。");
            var text = child.Current.Name;
            if (text.Length > 32768) throw new ProbeBoundaryException("控件文本超过验证上限，已停止读取。");
            rows.Add(new(id, className, text));
        }
        Validate(binding, token);
        return rows;
    }

    private static void Validate(WindowBinding binding, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsWindow(binding.Handle) || !IsWindowVisible(binding.Handle) || IsIconic(binding.Handle))
            throw new ProbeBoundaryException("目标窗口关闭、最小化、隐藏或标题改变，已停止读取。");
        GetWindowThreadProcessId(binding.Handle, out var id);
        using var process = Process.GetProcessById((int)id);
        if (id != binding.ProcessId || process.ProcessName != "Weixin" || process.StartTime.ToUniversalTime().Ticks != binding.StartTime)
            throw new ProbeBoundaryException("目标窗口或进程身份改变，已停止读取。");
        if (binding.Mode == CaptureMode.MainWindow)
        {
            var root = AutomationElement.FromHandle(binding.Handle);
            if (root.Current.ClassName != "mmui::MainWindow" || !MainHeaderMatches(root, binding.Group, token))
                throw new ProbeBoundaryException("当前聊天已改变或群标题无法核验，已停止并丢弃本次快照。请切回指定群再开始。");
        }
        else if (Title(binding.Handle) != binding.Group)
            throw new ProbeBoundaryException("独立窗口标题改变，已停止读取。");
    }

    private static bool MainHeaderMatches(AutomationElement root, string group, CancellationToken token)
    {
        // Header-only names are used for target identity. Never inspect the session/sidebar list.
        token.ThrowIfCancellationRequested();
        var headers = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ClassNameProperty, "mmui::ChatTitleBarChatRoomView"));
        var visible = headers.Cast<AutomationElement>().Where(h => !h.Current.IsOffscreen).ToArray();
        if (visible.Length != 1) return false;
        var queue = new Queue<(AutomationElement Node, int Depth)>();
        queue.Enqueue((visible[0], 0));
        var visited = 0;
        var matched = false;
        while (queue.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            if (++visited > 80) return false;
            var (node, depth) = queue.Dequeue();
            var current = node.Current;
            if (current.ProcessId != root.Current.ProcessId) return false;
            if (!current.IsOffscreen && GroupHeaderPolicy.Matches(current.Name, group)) matched = true;
            var child = TreeWalker.RawViewWalker.GetFirstChild(node);
            if (depth >= 4 && child != null) return false;
            while (child != null)
            {
                if (queue.Count + visited >= 80) return false;
                queue.Enqueue((child, depth + 1));
                child = TreeWalker.RawViewWalker.GetNextSibling(child);
            }
        }
        return matched;
    }

    private static string Title(IntPtr handle)
    {
        var text = new StringBuilder(1024);
        GetWindowText(handle, text, text.Capacity);
        return text.ToString();
    }
    private delegate bool WindowCallback(IntPtr handle, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr handle, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint id);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
}
