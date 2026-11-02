namespace MessageAssistant.Core;

public enum RecordAuditState { Pending, Reviewed, Excluded }
public enum AuditSelection { All, Pending, Reviewed, Excluded }
public sealed record SourceEvidence(string? RoomId, string? NativeMessageId, string? SenderCandidate, string SenderEvidence, DateTimeOffset? SentAt, DateTimeOffset? ObservedAt)
{
    public ConversationKind Kind {get;init;}
    public bool SenderVerified => false; // No verified sender identity is exposed by the current adapter.
    public string Display => $"{(Kind==ConversationKind.Direct?"私聊用户ID":"群ID")}：{RoomId ?? "未提供"} · 来源消息ID：{NativeMessageId ?? "未提供"}\n发送者线索：{SenderCandidate ?? "未知"}（{SenderEvidence}）\n发送时间：{Time(SentAt)} · 观察时间：{Time(ObservedAt)}";
    private static string Time(DateTimeOffset? value) => value is null ? "未提供" : TimeZoneInfo.ConvertTime(value.Value, OverviewTime.Zone).ToString("yyyy-MM-dd HH:mm:ss zzz");
}
public sealed record AuditCounts(long Total, long Pending, long Reviewed, long Excluded);
public sealed record RecordAuditSnapshot(OverviewFilter Filter, AuditSelection Selection, AuditCounts Counts,
    IReadOnlyList<MessageRecord> Records, IReadOnlyDictionary<string, IReadOnlyList<ReviewEvent>> History, DateTimeOffset GeneratedAt)
{
    public string SelectionLabel => RecordAudit.SelectionName(Selection);
}
public static class RecordAudit
{
    public static SourceEvidence Source(MessageRecord message)
    {
        var identity = message.Origin is MessageOrigin.WeChatGroup or MessageOrigin.WeChatPrivate ? message.NativeIdentity : null;
        string? sender = identity is null||identity.Kind==ConversationKind.Direct ? null : SourceTextView.ForWeChat(message.RawText).Sender;
        return new(identity?.RoomId, identity?.ServerId, sender, sender is null ? "没有可核验的发送者字段" : "正文前缀线索，身份未核验", identity?.SentAt, identity?.ObservedAt){Kind=identity?.Kind??ConversationKind.Group};
    }
    public static string StateName(RecordAuditState value) => value switch { RecordAuditState.Pending => "待核对", RecordAuditState.Reviewed => "已复核", _ => "已排除报告" };
    public static string SelectionName(AuditSelection value) => value switch { AuditSelection.All => "全部记录", AuditSelection.Pending => "待核对", AuditSelection.Reviewed => "已复核", _ => "已排除报告" };
    public static bool Matches(MessageRecord message, AuditSelection selection) => selection switch
    {
        AuditSelection.All => true, AuditSelection.Pending => message.AuditState == RecordAuditState.Pending,
        AuditSelection.Reviewed => message.AuditState == RecordAuditState.Reviewed,
        AuditSelection.Excluded => message.AuditState == RecordAuditState.Excluded, _ => throw new ArgumentException("核对状态无效。")
    };
    public static string HistoryText(ReviewEvent entry)
    {
        string revision = entry.BeforeRevision is null || entry.AfterRevision is null ? "旧记录未保存修订元数据" : $"修订 {entry.BeforeRevision} → {entry.AfterRevision}";
        string disposition = entry.AfterExcluded is null ? "旧记录未保存报告状态" : entry.AfterExcluded.Value ? "已排除报告" : "纳入报告范围";
        return $"{TimeZoneInfo.ConvertTime(entry.At, OverviewTime.Zone):MM-dd HH:mm:ss} · {entry.Action} · {revision}\n{entry.Before.Summary} → {entry.After.Summary} · {disposition}\n原因/备注：{entry.Note ?? "未填写"}";
    }
}
