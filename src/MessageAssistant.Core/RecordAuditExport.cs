using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace MessageAssistant.Core;
public static class RecordAuditExport
{
    private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string RelationshipNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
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
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            Part(zip, "[Content_Types].xml", x => {
                x.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
                Element(x, "Default", ("Extension", "rels"), ("ContentType", "application/vnd.openxmlformats-package.relationships+xml"));
                Element(x, "Default", ("Extension", "xml"), ("ContentType", "application/xml"));
                Element(x, "Override", ("PartName", "/xl/workbook.xml"), ("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"));
                for (int i = 1; i <= 3; i++) Element(x, "Override", ("PartName", $"/xl/worksheets/sheet{i}.xml"), ("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"));
                x.WriteEndElement();
            });
            Part(zip, "_rels/.rels", x => { x.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships"); Element(x, "Relationship", ("Id", "rId1"), ("Type", RelationshipNs + "/officeDocument"), ("Target", "xl/workbook.xml")); x.WriteEndElement(); });
            Part(zip, "xl/workbook.xml", x => {
                x.WriteStartElement("workbook", MainNs); x.WriteAttributeString("xmlns", "r", null, RelationshipNs); x.WriteStartElement("sheets");
                int index = 0; foreach (string name in new[] { "范围与说明", "原始记录", "操作历史" }) { index++; x.WriteStartElement("sheet"); x.WriteAttributeString("name", name); x.WriteAttributeString("sheetId", index.ToString(CultureInfo.InvariantCulture)); x.WriteAttributeString("r", "id", RelationshipNs, "rId" + index); x.WriteEndElement(); }
                x.WriteEndElement(); x.WriteEndElement();
            });
            Part(zip, "xl/_rels/workbook.xml.rels", x => { x.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships"); for (int i = 1; i <= 3; i++) Element(x, "Relationship", ("Id", "rId" + i), ("Type", RelationshipNs + "/worksheet"), ("Target", $"worksheets/sheet{i}.xml")); x.WriteEndElement(); });
            object?[][] summary = [
                ["项目", "内容"], ["范围", snapshot.Filter.Label], ["时间范围", snapshot.Filter.Window is null ? "全部时间" : OverviewTime.Describe(snapshot.Filter.Window)],
                ["群组筛选", snapshot.Filter.Group], ["搜索", snapshot.Filter.Query], ["包含演示", snapshot.Filter.IncludeSynthetic ? "是" : "否"],
                ["核对状态", snapshot.SelectionLabel], ["快照时间", At(snapshot.GeneratedAt)], ["导出记录", snapshot.Records.Count],
                ["范围总记录", snapshot.Counts.Total], ["范围待核对", snapshot.Counts.Pending], ["范围已复核", snapshot.Counts.Reviewed], ["范围已排除", snapshot.Counts.Excluded],
                ["说明", "发送者前缀仅为未核验线索；分类成功不等于人工确认。原文分段按顺序拼接；非法XML字符以\\uXXXX可见形式保留。"],
                ["说明", "本文件是固定快照。之后到达或修改的记录需刷新后另行导出。排除报告不删除原文，恢复纳入不等于人工复核。"] ];
            Sheet(zip, 1, summary); Sheet(zip, 2, MessageRows(snapshot, splitRaw: true)); Sheet(zip, 3, HistoryRows(snapshot));
        }
        return output.ToArray();
    }
    private static IEnumerable<object?[]> MessageRows(RecordAuditSnapshot snapshot, bool splitRaw)
    {
        int chunks = splitRaw ? Math.Max(1, snapshot.Records.Select(x => Split(XmlSafe(x.RawText)).Length).DefaultIfEmpty(1).Max()) : 1;
        if(chunks+15>16384)throw new InvalidOperationException("原文超过Excel列数上限，请使用JSON导出。");
        yield return new object?[] { "记录ID", "来源消息ID", "群ID", "群组", "来源", "记录时间", "观察时间", "发送者线索", "身份依据", "核对状态", "修订", "初始分类", "当前分类", "报告状态原因", "复核备注" }.Concat(Enumerable.Range(1, chunks).Select(x => (object?)(splitRaw ? "原文分段" + x : "原文（CSV安全转义）"))).ToArray();
        foreach (var message in snapshot.Records)
        {
            var source = message.SourceEvidence;
            var fields = new object?[] { message.Id, source.NativeMessageId, source.RoomId, message.GroupName, message.OriginLabel, At(message.CreatedAt), source.ObservedAt is null ? "未提供" : At(source.ObservedAt.Value), source.SenderCandidate ?? "未知", source.SenderEvidence, message.AuditLabel, message.Revision, message.Automatic.Summary, message.Current.Summary, message.DispositionNote, message.ReviewNote };
            var raw = splitRaw ? Split(XmlSafe(message.RawText)) : [message.RawText];
            yield return fields.Concat(Enumerable.Range(0, chunks).Select(i => (object?)(i < raw.Length ? raw[i] : ""))).ToArray();
        }
    }
    private static IEnumerable<object?[]> HistoryRows(RecordAuditSnapshot snapshot)
    {
        yield return ["记录ID", "操作ID", "操作时间", "操作", "修改前修订", "修改后修订", "修改前复核状态", "修改后复核状态", "修改前排除状态", "修改后排除状态", "修改前分类", "修改后分类", "原因/备注"];
        foreach (var message in snapshot.Records) foreach (var e in snapshot.History[message.Id]) yield return [message.Id, e.Id, At(e.At), e.Action, e.BeforeRevision?.ToString() ?? "未知（旧记录）", e.AfterRevision?.ToString() ?? "未知（旧记录）", e.BeforeReview?.ToString() ?? "未知（旧记录）", e.AfterReview?.ToString() ?? "未知（旧记录）", e.BeforeExcluded?.ToString() ?? "未知（旧记录）", e.AfterExcluded?.ToString() ?? "未知（旧记录）", e.Before.Summary, e.After.Summary, e.Note];
    }
    private static string At(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, OverviewTime.Zone).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
    private static string[] Split(string text)
    {
        var chunks = new List<string>(); int start = 0;
        while (start < text.Length) { int length = Math.Min(32000, text.Length - start); if (start + length < text.Length && char.IsHighSurrogate(text[start + length - 1])) length--; chunks.Add(text.Substring(start, length)); start += length; }
        return chunks.Count == 0 ? [""] : chunks.ToArray();
    }
    private static string XmlSafe(string text)
    {
        var value = new StringBuilder();
        for (int i = 0; i < text.Length; i++) { char c = text[i]; if (XmlConvert.IsXmlChar(c)) value.Append(c); else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { value.Append(c).Append(text[++i]); } else value.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)); }
        return value.ToString();
    }
    private static void Sheet(ZipArchive zip, int number, IEnumerable<object?[]> rows)
    {
        Part(zip, $"xl/worksheets/sheet{number}.xml", x => {
            x.WriteStartElement("worksheet", MainNs); x.WriteStartElement("sheetData"); int rowNumber = 0;
            foreach (var row in rows) { rowNumber++; if(rowNumber>1048576)throw new InvalidOperationException("记录超过Excel行数上限，请缩小范围或使用JSON导出。"); x.WriteStartElement("row"); x.WriteAttributeString("r", rowNumber.ToString(CultureInfo.InvariantCulture)); for (int i = 0; i < row.Length; i++) {
                x.WriteStartElement("c"); x.WriteAttributeString("r", Column(i) + rowNumber);
                if (row[i] is int or long) x.WriteElementString("v", Convert.ToString(row[i], CultureInfo.InvariantCulture));
                else { string text = XmlSafe(row[i]?.ToString() ?? ""); if (text.Length > 32767) throw new InvalidOperationException("字段超过Excel单元格上限，请使用JSON保留完整内容。"); x.WriteAttributeString("t", "inlineStr"); x.WriteStartElement("is"); x.WriteStartElement("t"); x.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve"); x.WriteString(text); x.WriteEndElement(); x.WriteEndElement(); }
                x.WriteEndElement();
            } x.WriteEndElement(); } x.WriteEndElement(); x.WriteEndElement();
        });
    }
    private static string Column(int value) { string result = ""; for (value++; value > 0; value = (value - 1) / 26) result = (char)('A' + (value - 1) % 26) + result; return result; }
    private static void Part(ZipArchive zip, string path, Action<XmlWriter> action) { using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open(); using var x = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }); x.WriteStartDocument(); action(x); x.WriteEndDocument(); }
    private static void Element(XmlWriter x, string name, params (string Key, string Value)[] attributes) { x.WriteStartElement(name); foreach (var (key, value) in attributes) x.WriteAttributeString(key, value); x.WriteEndElement(); }
}
