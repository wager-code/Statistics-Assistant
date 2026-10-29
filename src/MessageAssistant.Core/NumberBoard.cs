using System.Globalization;
using System.Text;

namespace MessageAssistant.Core;

public sealed record MessageKey(string Id, int Revision);
public sealed record NumberTotal(string Number, decimal Amount);
public sealed record NumberBoardPartition(BetContext Context, IReadOnlyList<NumberTotal> Numbers,
    IReadOnlyList<NumberTotal> Tails, long IncludedMessages)
{
    public string Display => Context.Display;
    public decimal NumberAmount => Numbers.Sum(i => i.Amount);
    public decimal TailAmount => Tails.Sum(i => i.Amount);
    public decimal CombinedAmount => NumberAmount + TailAmount;
}
public sealed record BoardRow(MessageRecord Message, bool Counted, string Status)
{
    public string RawText => Message.RawText;
    public string Detail => $"{Message.Metadata} · {BetContext.For(Message).Display} · {Status}";
}
public sealed record NumberBoardSnapshot(OverviewFilter Filter, IReadOnlyList<NumberTotal> Numbers,
    IReadOnlyList<NumberTotal> Tails, decimal NumberAmount, decimal TailAmount, long IncludedMessages,
    long ExcludedMessages, IReadOnlyList<BoardRow> Recent, IReadOnlyList<MessageKey> Keys)
{
    public decimal CombinedAmount => NumberAmount + TailAmount;
    public IReadOnlyList<NumberBoardPartition> Partitions { get; init; } = [];
    // Full scoped snapshot for export; Recent is intentionally limited to 100 UI rows.
    public IReadOnlyList<BoardRow> ExportRows { get; init; } = [];
}
public sealed record OverviewWorkspace(OverviewSnapshot Statistics, NumberBoardSnapshot Numbers);

public sealed class NumberBoardAccumulator(OverviewFilter filter)
{
    private readonly decimal[] _numbers = new decimal[49], _tails = new decimal[10];
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly List<MessageKey> _keys = [];
    private readonly List<BoardRow> _recent = [];
    private readonly List<BoardRow> _exportRows = [];
    private readonly Dictionary<BetContext, (decimal[] Numbers, decimal[] Tails, long Messages)> _partitions = [];
    private long _included, _excluded;
    public void Add(MessageRecord message)
    {
        if (filter.Window is not null && !filter.Window.Contains(message.CreatedAt)) return;
        if (!filter.IncludeSynthetic && message.Origin == MessageOrigin.Synthetic) return;
        if (!message.GroupName.Contains(filter.Group, StringComparison.OrdinalIgnoreCase)) return;
        if (filter.Query.Length > 0 && !message.RawText.Contains(filter.Query, StringComparison.OrdinalIgnoreCase)
            && !(message.Current.Category?.Contains(filter.Query, StringComparison.OrdinalIgnoreCase) ?? false)) return;
        if (!_ids.Add(message.Id)) return;
        _keys.Add(new(message.Id, message.Revision));
        var result = message.Current;
        string? excluded = !result.IsRecognized ? "未归类，未计入"
            : result.Items.Length == 0 ? "无号码金额，未计入"
            : result.Items.Length > NumberAmountParser.MaxItems || !NumberAmountParser.HasValidTargets(result) ? "字段无效，未计入"
            : message.ReviewStatus == ReviewStatus.Unreviewed && result.Items.GroupBy(i => (i.Kind, int.Parse(i.Number, CultureInfo.InvariantCulture))).Any(g => g.Count() > 1)
                ? "含重复号码，请确认后累计" : null;
        if (excluded is null)
        {
            var context = BetContext.For(message);
            var partition = _partitions.GetValueOrDefault(context);
            if (partition.Numbers is null) partition = (new decimal[49], new decimal[10], 0);
            foreach (var item in result.Items)
            {
                int n = int.Parse(item.Number, CultureInfo.InvariantCulture);
                if (item.Kind == TargetKind.Number) { _numbers[n - 1] += item.Amount; partition.Numbers[n - 1] += item.Amount; }
                else { _tails[n] += item.Amount; partition.Tails[n] += item.Amount; }
            }
            _partitions[context] = (partition.Numbers, partition.Tails, partition.Messages + 1);
            _included++;
        }
        else _excluded++;
        // Caller streams newest first. All rows contribute to sums; only the latest 100 are rendered.
        var row = new BoardRow(message, excluded is null,
            excluded ?? (message.ReviewStatus == ReviewStatus.Unreviewed ? "已计入 · 待复核" : "已计入 · " + message.ReviewLabel));
        _exportRows.Add(row);
        if (_recent.Count < 100) _recent.Add(row);
    }
    public NumberBoardSnapshot Finish() => new(filter,
        _numbers.Select((a, i) => new NumberTotal((i + 1).ToString("D2"), a)).ToArray(),
        _tails.Select((a, i) => new NumberTotal(i.ToString(CultureInfo.InvariantCulture), a)).ToArray(),
        _numbers.Sum(), _tails.Sum(), _included, _excluded, _recent.ToArray(), _keys.ToArray())
    { Partitions = BuildPartitions(), ExportRows = _exportRows.ToArray() };

    private NumberBoardPartition[] BuildPartitions() =>
        (from market in Enum.GetValues<BetMarket>() from play in Enum.GetValues<BetPlay>()
         let context = new BetContext(market, play)
         let partition = _partitions.GetValueOrDefault(context)
         select new NumberBoardPartition(context,
             Enumerable.Range(1, 49).Select(n => new NumberTotal(n.ToString("D2"), partition.Numbers?[n - 1] ?? 0)).ToArray(),
             Enumerable.Range(0, 10).Select(n => new NumberTotal(n.ToString(CultureInfo.InvariantCulture), partition.Tails?[n] ?? 0)).ToArray(),
             partition.Messages)).ToArray();
}

public static class NumberBoardCsv
{
    public static string Write(NumberBoardSnapshot snapshot)
    {
        var output = new StringBuilder("开奖类别,玩法,类型,号码或尾组,累计金额（元）\r\n");
        foreach (var partition in snapshot.Partitions)
        {
            string prefix = partition.Context.MarketLabel + "," + partition.Context.PlayLabel + ",";
            foreach (var item in partition.Numbers) output.Append(prefix).Append("号码,").Append(item.Number).Append(',').Append(Money(item.Amount)).Append("\r\n");
            foreach (var item in partition.Tails.Where(t => t.Amount != 0)) output.Append(prefix).Append("尾组,").Append(item.Number).Append("尾组,").Append(Money(item.Amount)).Append("\r\n");
        }
        // Compatibility for snapshots supplied by earlier callers.
        if (snapshot.Partitions.Count == 0)
            foreach (var item in snapshot.Numbers) output.Append("澳门,平码,号码,").Append(item.Number).Append(',').Append(Money(item.Amount)).Append("\r\n");
        output.Append(",,");
        output.Append("合计,号码金额,").Append(Money(snapshot.NumberAmount)).Append("\r\n");
        if (snapshot.Partitions.Count == 0)
            foreach (var item in snapshot.Tails.Where(t => t.Amount != 0)) output.Append("澳门,平码,尾组,").Append(item.Number).Append("尾组,").Append(Money(item.Amount)).Append("\r\n");
        if (snapshot.TailAmount != 0)
        {
            output.Append(",,合计,尾组金额,").Append(Money(snapshot.TailAmount)).Append("\r\n");
            output.Append(",,合计,号码及尾组金额,").Append(Money(snapshot.CombinedAmount)).Append("\r\n");
        }
        output.Append(",,范围,").Append(Escape(snapshot.Filter.Label + " · " + (snapshot.Filter.Window is null ? "全部时间" : OverviewTime.Describe(snapshot.Filter.Window))))
            .Append(",\r\n,,群组,").Append(Escape(snapshot.Filter.Group.Length == 0 ? "全部" : snapshot.Filter.Group)).Append(",\r\n,,演示数据,")
            .Append(snapshot.Filter.IncludeSynthetic ? "包含" : "排除").Append(",\r\n,,计入消息,").Append(snapshot.IncludedMessages).Append(",\r\n,,未计入消息,").Append(snapshot.ExcludedMessages).Append(",\r\n");
        return output.ToString();
    }
    public static string Money(decimal amount) => amount.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Escape(string value)
    {
        if (value.TrimStart().StartsWith('=') || value.TrimStart().StartsWith('+') || value.TrimStart().StartsWith('-') || value.TrimStart().StartsWith('@')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
