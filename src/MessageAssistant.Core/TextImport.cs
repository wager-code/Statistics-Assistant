using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MessageAssistant.Core;

public sealed record ImportedMessage(int Row, string Text, string Group, DateTimeOffset? At, bool UseTimeIdentity = true);

// Plain text imports never acquire native-message identities or trust exported recognition fields.
public static class TextImport
{
    public const int MaxBytes = 5 * 1024 * 1024, MaxMessages = 10000;
    public static IReadOnlyList<ImportedMessage> Parse(string extension, byte[] bytes, string defaultGroup = "手动导入")
    {
        if (bytes.Length > MaxBytes) throw new ArgumentException("导入文件不能超过5MB。");
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { throw new ArgumentException("文件需要使用UTF-8编码，请另存为UTF-8后导入。"); }
        var rows = extension.ToLowerInvariant() switch
        {
            ".txt" => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select((s, i) => new ImportedMessage(i + 1, s, defaultGroup, null)).Where(x => !string.IsNullOrWhiteSpace(x.Text)).ToArray(),
            ".csv" => Csv(text, defaultGroup),
            ".json" => Json(text, defaultGroup),
            _ => throw new ArgumentException("请选择TXT、CSV或JSON文件。")
        };
        if (rows.Length is 0 or > MaxMessages) throw new ArgumentException("每次导入需要1–10000条消息。");
        foreach (var row in rows) Validate(row);
        return rows;
    }
    public static void Validate(ImportedMessage row)
    {
        if (string.IsNullOrWhiteSpace(row.Text) || row.Text.Length > NumberAmountParser.MaxInputLength || row.Text.Contains('\0')) throw new ArgumentException($"第{row.Row}条正文为空、过长或含无效字符。");
        if (string.IsNullOrWhiteSpace(row.Group) || row.Group.Length > 100 || row.Group.Contains('\0')) throw new ArgumentException($"第{row.Row}条群组名称需要1–100字。");
        if (row.At is { Year: < 1970 }) throw new ArgumentException($"第{row.Row}条时间不能早于1970年。");
    }
    private static DateTimeOffset? Time(string? value, int row)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}T.*(?:Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)) || !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            throw new ArgumentException($"第{row}条时间应为带时区的ISO时间，例如2026-10-29T09:00:00+08:00。");
        return at;
    }
    private static ImportedMessage[] Json(string text, string group)
    {
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32 });
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object) root = Field(root, "Messages");
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > MaxMessages) throw new ArgumentException("JSON需要为消息数组，或含Messages数组的导出对象。");
            return root.EnumerateArray().Select((item, i) =>
            {
                if (item.ValueKind != JsonValueKind.Object) throw new ArgumentException($"第{i + 1}条需要是消息对象。");
                var supplied = Field(item, "ImportHadTimestamp");
                if (supplied.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException("ImportHadTimestamp必须为布尔值。");
                return new ImportedMessage(i + 1, String(item, "text", "RawText") ?? "", String(item, "group", "GroupName") ?? group, Time(String(item, "time", "CreatedAt"), i + 1), supplied.ValueKind != JsonValueKind.False);
            }).ToArray();
        }
        catch (JsonException) { throw new ArgumentException("JSON格式不正确，尚未导入任何记录。"); }
    }
    private static JsonElement Field(JsonElement item, params string[] names)
    {
        var matches = item.EnumerateObject().Where(x => names.Contains(x.Name, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (matches.Length > 1) throw new ArgumentException("JSON中存在重复或含义相同的字段。");
        return matches.Length == 0 ? default : matches[0].Value;
    }
    private static string? String(JsonElement item, params string[] names)
    {
        var value = Field(item, names);
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new ArgumentException("正文、群组和时间字段必须是字符串。");
        return value.GetString();
    }
    private static ImportedMessage[] Csv(string text, string group)
    {
        var all = new List<string[]>(); var fields = new List<string>(); var field = new StringBuilder();
        bool quoted = false, ended = false;
        void AddField() { fields.Add(field.ToString()); field.Clear(); ended = false; if (fields.Count > 3) throw new ArgumentException("CSV最多包含text、group、time三列。"); }
        void AddRow() { AddField(); if (fields.Any(x => !string.IsNullOrWhiteSpace(x))) all.Add(fields.ToArray()); fields.Clear(); if (all.Count > MaxMessages + 1) throw new ArgumentException("CSV消息超过10000条。"); }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted) { if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; } else { quoted = false; ended = true; } } else field.Append(c); continue; }
            if (c == ',') { AddField(); continue; }
            if (c is '\r' or '\n') { if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++; AddRow(); continue; }
            if (ended) throw new ArgumentException("CSV引号后只能出现逗号或换行。");
            if (c == '"') { if (field.Length != 0) throw new ArgumentException("CSV字段中间的引号需要转义。"); quoted = true; } else field.Append(c);
        }
        if (quoted) throw new ArgumentException("CSV引号没有闭合。");
        if (field.Length > 0 || fields.Count > 0 || ended) AddRow();
        if (all.Count == 0) return [];
        string[] header = all[0].Select(x => x.Trim().ToLowerInvariant() switch { "正文" => "text", "群组" => "group", "时间" => "time", var v => v }).ToArray();
        if (!header.Contains("text") || header.Distinct().Count() != header.Length || header.Any(x => x is not ("text" or "group" or "time"))) throw new ArgumentException("CSV首行需要text列，可选group、time列；也支持正文、群组、时间。");
        return all.Skip(1).Select((row, i) =>
        {
            if (row.Length != header.Length) throw new ArgumentException($"CSV第{i + 2}条列数不一致。");
            string Value(string name) => Array.IndexOf(header, name) is var index && index >= 0 ? row[index] : "";
            return new ImportedMessage(i + 2, Value("text"), string.IsNullOrWhiteSpace(Value("group")) ? group : Value("group"), Time(Value("time"), i + 2));
        }).ToArray();
    }
}
