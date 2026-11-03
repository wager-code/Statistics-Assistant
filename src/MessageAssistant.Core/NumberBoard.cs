using System.Globalization;
using System.Text;

namespace MessageAssistant.Core;

public sealed record MessageKey(string Id, int Revision);
public sealed record NumberTotal(string Number, decimal Amount);
public sealed record BoardRow(MessageRecord Message, bool Counted, string Status)
{
    public string RawText => Message.RawText;
    public string Detail => $"{Message.Metadata} · {Status}";
}
public sealed record NumberBoardSnapshot(OverviewFilter Filter, IReadOnlyList<NumberTotal> Numbers,
    IReadOnlyList<NumberTotal> Tails, decimal NumberAmount, decimal TailAmount, long IncludedMessages,
    long ExcludedMessages, IReadOnlyList<BoardRow> Recent, IReadOnlyList<MessageKey> Keys)
{
    public decimal CombinedAmount => NumberAmount + TailAmount;
}
public sealed record OverviewWorkspace(OverviewSnapshot Statistics, NumberBoardSnapshot Numbers);

public sealed class NumberBoardAccumulator(OverviewFilter filter)
{
    private readonly decimal[] _numbers = new decimal[49], _tails = new decimal[10];
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly List<MessageKey> _keys = [];
    private readonly List<BoardRow> _recent = [];
    private long _included, _excluded;
    public void Add(MessageRecord message)
    {
        if (filter.Window is not null && !filter.Window.Contains(message.CreatedAt)) return;
        if (!filter.IncludeSynthetic && message.Origin == MessageOrigin.Synthetic) return;
        if (!ConversationFilter.Matches(message.GroupName,message.NativeIdentity?.RoomId,filter.Group,message.ManualSessionId)) return;
        if (filter.Query.Length > 0 && !message.RawText.Contains(filter.Query, StringComparison.OrdinalIgnoreCase)
            && !(message.Current.Category?.Contains(filter.Query, StringComparison.OrdinalIgnoreCase) ?? false)) return;
        if (!MessageClassification.Matches(message,filter)) return;
        if (!_ids.Add(message.Id)) return;
        _keys.Add(new(message.Id, message.Revision));
        var result = message.Current;
        string? excluded = NumberBoardPolicy.ExclusionReason(message);
        if (excluded is null)
        {
            foreach (var item in result.Items)
            {
                int n = int.Parse(item.Number, CultureInfo.InvariantCulture);
                if (item.Kind == TargetKind.Number) _numbers[n - 1] += item.Amount; else _tails[n] += item.Amount;
            }
            _included++;
        }
        else _excluded++;
        // Caller streams newest first. All rows contribute to sums; only the latest 100 are rendered.
        if (_recent.Count < 100) _recent.Add(new(message, excluded is null,
            excluded ?? (message.ReviewStatus == ReviewStatus.Unreviewed ? "已计入 · 待复核" : "已计入 · " + message.ReviewLabel)));
    }
    public NumberBoardSnapshot Finish() => new(filter,
        _numbers.Select((a, i) => new NumberTotal((i + 1).ToString("D2"), a)).ToArray(),
        _tails.Select((a, i) => new NumberTotal(i.ToString(CultureInfo.InvariantCulture), a)).ToArray(),
        _numbers.Sum(), _tails.Sum(), _included, _excluded, _recent.ToArray(), _keys.ToArray());
}

public static class NumberBoardCsv
{
    public static string Write(NumberBoardSnapshot snapshot)
    {
        var output = new StringBuilder("类型,号码或尾组,累计金额（元）\r\n");
        foreach (var item in snapshot.Numbers) output.Append("号码,").Append(item.Number).Append(',').Append(Money(item.Amount)).Append("\r\n");
        output.Append("合计,号码金额,").Append(Money(snapshot.NumberAmount)).Append("\r\n");
        foreach (var item in snapshot.Tails.Where(t => t.Amount != 0)) output.Append("尾组,").Append(item.Number).Append("尾组,").Append(Money(item.Amount)).Append("\r\n");
        if (snapshot.TailAmount != 0)
        {
            output.Append("合计,尾组金额,").Append(Money(snapshot.TailAmount)).Append("\r\n");
            output.Append("合计,号码及尾组金额,").Append(Money(snapshot.CombinedAmount)).Append("\r\n");
        }
        output.Append("范围,").Append(Escape(snapshot.Filter.Label + " · " + (snapshot.Filter.Window is null ? "全部时间" : OverviewTime.Describe(snapshot.Filter.Window))))
            .Append(",\r\n群组,").Append(Escape(snapshot.Filter.Group.Length == 0 ? "全部" : snapshot.Filter.Group)).Append(",\r\n演示数据,")
            .Append(snapshot.Filter.IncludeSynthetic ? "包含" : "排除").Append(",\r\n计入消息,").Append(snapshot.IncludedMessages).Append(",\r\n未计入消息,").Append(snapshot.ExcludedMessages).Append(",\r\n");
        output.Append("彩种,").Append(Escape(snapshot.Filter.Market.Length==0?"全部":snapshot.Filter.Market)).Append("\r\n玩法,").Append(Escape(snapshot.Filter.Play.Length==0?"全部":snapshot.Filter.Play)).Append("\r\n");
        return output.ToString();
    }
    public static string Money(decimal amount) => amount.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Escape(string value)
    {
        if (value.TrimStart().StartsWith('=') || value.TrimStart().StartsWith('+') || value.TrimStart().StartsWith('-') || value.TrimStart().StartsWith('@')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}

public static class NumberBoardPolicy
{
    public static string? ExclusionReason(MessageRecord message)
    {
        return message.ExcludedFromReports ? "人工排除报告，原文保留"
            : message.Current.SourceLabel?.StartsWith("待确认|",StringComparison.Ordinal)==true ? "彩种待确认，未计入"
            : !message.Current.IsRecognized ? "未归类，未计入"
            : message.Current.Items.Length == 0 ? "无号码金额，未计入"
            : message.Current.Items.Length > NumberAmountParser.MaxItems || !NumberAmountParser.HasValidTargets(message.Current) ? "字段无效，未计入"
            : message.ReviewStatus == ReviewStatus.Unreviewed && message.Current.RuleVersion != PastedBetParser.Version && message.Current.Items.GroupBy(i => (i.Kind, int.Parse(i.Number, CultureInfo.InvariantCulture))).Any(g => g.Count() > 1)
                ? "含重复号码，请确认后累计" : null;
    }
}
