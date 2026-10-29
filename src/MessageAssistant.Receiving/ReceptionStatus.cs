namespace MessageAssistant.Receiving;
public enum ReceptionPhase { Diagnostic, Disabled, NoGroups, WaitingClient, Connecting, Receiving, Stopping, Stopped, Faulted }
public sealed record ReceptionStatus(ReceptionPhase Phase, string Detail, int ActiveGroups, long Saved, long Duplicates, DateTimeOffset? LastSavedAt)
{
    public string Title => Phase switch
    {
        ReceptionPhase.Diagnostic => "模拟验收 · 真实接收关闭",
        ReceptionPhase.Disabled => "自动接收已关闭",
        ReceptionPhase.NoGroups => "尚未开启监控群",
        ReceptionPhase.WaitingClient => "等待微信",
        ReceptionPhase.Connecting => "正在连接接收组件",
        ReceptionPhase.Receiving => "接收组件已连接",
        ReceptionPhase.Stopping => "正在停止接收",
        ReceptionPhase.Stopped => "接收已停止",
        _ => "接收需要处理"
    };
    public bool CanRetry => Phase is ReceptionPhase.Faulted or ReceptionPhase.Stopped;
    public string Counts => $"本次入库 {Saved} 条 · 重复丢弃 {Duplicates} 次 · " + (LastSavedAt is null ? "尚无新消息入库" : $"最后入库 {LastSavedAt.Value.ToLocalTime():MM-dd HH:mm:ss}");
}
