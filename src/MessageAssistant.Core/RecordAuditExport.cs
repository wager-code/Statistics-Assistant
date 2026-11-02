using System.Globalization;
using System.Text;
using System.Xml;

namespace MessageAssistant.Core;
public static class RecordAuditExport
{
    public static void Validate(RecordAuditSnapshot snapshot)
    {
        var c = snapshot.Counts;
        long expected = snapshot.Selection switch { AuditSelection.All => c.Total, AuditSelection.Pending => c.Pending, AuditSelection.Reviewed => c.Reviewed, AuditSelection.Excluded => c.Excluded, _ => -1 };
        if (expected < 0 || c.Total != c.Pending + c.Reviewed + c.Excluded || c.Pending < 0 || c.Reviewed < 0 || c.Excluded < 0 || snapshot.Records.Count != expected || snapshot.Records.Select(x => x.Id).Distinct().Count() != expected || snapshot.Records.Any(x => !RecordAudit.Matches(x, snapshot.Selection))) throw new InvalidOperationException("核对快照不完整，请刷新后重试。");
        var ids = snapshot.Records.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        if (snapshot.History.Count != ids.Count || snapshot.History.Any(x => !ids.Contains(x.Key) || x.Value.Any(e => e.MessageId != x.Key))) throw new InvalidOperationException("历史与消息快照不一致。");
    }
    public static string Csv(RecordAuditSnapshot snapshot)
    {
        Validate(snapshot);
        var builder = new StringBuilder();
        foreach (var row in MessageRows(snapshot, splitRaw: false)) builder.AppendJoin(',', row.Select(x => SafeCsv(x?.ToString() ?? ""))).Append("\r\n");
        return builder.ToString();
    }
    private static string SafeCsv(string text)
    {
        string trimmed = text.TrimStart();
        if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]) || text.StartsWith('\t') || text.StartsWith('\r')) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
    public static byte[] Workbook(RecordAuditSnapshot snapshot)
    {
        Validate(snapshot);
            object?[][] summary = [
                ["项目", "内容"], ["范围", snapshot.Filter.Label], ["时间范围", snapshot.Filter.Window is null ? "全部时间" : OverviewTime.Describe(snapshot.Filter.Window)],
                ["群组筛选", snapshot.Filter.Group], ["彩种",snapshot.Filter.Market.Length==0?"全部":snapshot.Filter.Market], ["玩法",snapshot.Filter.Play.Length==0?"全部":snapshot.Filter.Play], ["搜索", snapshot.Filter.Query], ["包含演示", snapshot.Filter.IncludeSynthetic ? "是" : "否"],
                ["核对状态", snapshot.SelectionLabel], ["快照时间", At(snapshot.GeneratedAt)], ["导出记录", snapshot.Records.Count],
                ["范围总记录", snapshot.Counts.Total], ["范围待核对", snapshot.Counts.Pending], ["范围已复核", snapshot.Counts.Reviewed], ["范围已排除", snapshot.Counts.Excluded],
                ["说明", "发送者前缀仅为未核验线索；分类成功不等于人工确认。原文分段按顺序拼接；非法XML字符以\\uXXXX可见形式保留。"],
                ["说明", "本文件是固定快照。之后到达或修改的记录需刷新后另行导出。排除报告不删除原文，恢复纳入不等于人工复核。"] ];
        return SpreadsheetWorkbook.Write(("范围与说明",summary),("原始记录",MessageRows(snapshot,true)),("操作历史",HistoryRows(snapshot)));
    }
    private static IEnumerable<object?[]> MessageRows(RecordAuditSnapshot snapshot, bool splitRaw)
    {
        int chunks = splitRaw ? Math.Max(1, snapshot.Records.Select(x => Split(XmlSafe(x.RawText)).Length).DefaultIfEmpty(1).Max()) : 1;
        if(chunks+17>16384)throw new InvalidOperationException("原文超过Excel列数上限，请使用JSON导出。");
        yield return new object?[] { "记录ID", "来源消息ID", "群ID", "群组", "来源", "记录时间", "观察时间", "发送者线索", "身份依据", "核对状态", "修订", "初始分类", "当前分类", "报告状态原因", "复核备注" }.Concat(Enumerable.Range(1, chunks).Select(x => (object?)(splitRaw ? "原文分段" + x : "原文（CSV安全转义）"))).Concat(new object?[]{"彩种","玩法"}).ToArray();
        foreach (var message in snapshot.Records)
        {
            var source = message.SourceEvidence;
            var fields = new object?[] { message.Id, source.NativeMessageId, source.RoomId, message.GroupName, message.OriginLabel, At(message.CreatedAt), source.ObservedAt is null ? "未提供" : At(source.ObservedAt.Value), source.SenderCandidate ?? "未知", source.SenderEvidence, message.AuditLabel, message.Revision, message.Automatic.Summary, message.Current.Summary, message.DispositionNote, message.ReviewNote };
            var raw = splitRaw ? Split(XmlSafe(message.RawText)) : [message.RawText];
            yield return fields.Concat(Enumerable.Range(0, chunks).Select(i => (object?)(i < raw.Length ? raw[i] : ""))).Concat(new object?[]{MessageClassification.Market(message.Current),MessageClassification.Play(message.Current)}).ToArray();
        }
    }
    private static IEnumerable<object?[]> HistoryRows(RecordAuditSnapshot snapshot)
    {
        yield return ["记录ID", "操作ID", "操作时间", "操作", "修改前修订", "修改后修订", "修改前复核状态", "修改后复核状态", "修改前排除状态", "修改后排除状态", "修改前分类", "修改后分类", "原因/备注"];
        foreach (var message in snapshot.Records) foreach (var e in snapshot.History[message.Id]) yield return [message.Id, e.Id, At(e.At), e.Action, e.BeforeRevision?.ToString() ?? "未知（旧记录）", e.AfterRevision?.ToString() ?? "未知（旧记录）", e.BeforeReview?.ToString() ?? "未知（旧记录）", e.AfterReview?.ToString() ?? "未知（旧记录）", e.BeforeExcluded?.ToString() ?? "未知（旧记录）", e.AfterExcluded?.ToString() ?? "未知（旧记录）", e.Before.Summary, e.After.Summary, e.Note];
    }
    private static string At(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, OverviewTime.Zone).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
    internal static string[] Split(string text)
    {
        var chunks = new List<string>(); int start = 0;
        while (start < text.Length) { int length = Math.Min(32000, text.Length - start); if (start + length < text.Length && char.IsHighSurrogate(text[start + length - 1])) length--; chunks.Add(text.Substring(start, length)); start += length; }
        return chunks.Count == 0 ? [""] : chunks.ToArray();
    }
    internal static string XmlSafe(string text)
    {
        var value = new StringBuilder();
        for (int i = 0; i < text.Length; i++) { char c = text[i]; if (XmlConvert.IsXmlChar(c)) value.Append(c); else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { value.Append(c).Append(text[++i]); } else value.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)); }
        return value.ToString();
    }
}
