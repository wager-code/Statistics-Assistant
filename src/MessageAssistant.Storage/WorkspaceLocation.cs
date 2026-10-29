namespace MessageAssistant.Storage;

public static class WorkspaceLocation
{
    public static string Resolve(string executableDirectory, string localAppData, bool portable) =>
        Path.GetFullPath(portable ? Path.Combine(executableDirectory, "data") : Path.Combine(localAppData, "WeChatMessageAssistant", "data"));

    public static FileStream Acquire(string directory)
    {
        Directory.CreateDirectory(directory);
        try { return File.Open(Path.Combine(directory, "workspace.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new InvalidOperationException("该数据目录已由另一个助手窗口使用，请先关闭它再重试。"); }
    }
}
