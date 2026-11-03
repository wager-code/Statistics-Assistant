namespace MessageAssistant.Core;

public sealed record OverviewFilter(TimeWindow? Window, string Label, string Group = "", bool IncludeSynthetic = false, string Query = "", string Market = "", string Play = ""){[System.Text.Json.Serialization.JsonIgnore]public string? SessionName{get;init;}}
public sealed record OverviewFact(DateTimeOffset At, string Group, string? Category, ReviewStatus Review, MessageOrigin Origin){public string? GroupId {get;init;}public string? ManualSessionId {get;init;}}
public sealed record CountBreakdown(string Label, long Count)
{
    public string? GroupId {get;init;}
    public string Display => $"{Label}  ·  {Count} 条";
}
public sealed record TrendBucket(DateTimeOffset From, DateTimeOffset Until, string Label, long Count)
{
    public string Display => $"{Label}  ·  {Count} 条";
}
public sealed record OverviewStats(long Total, long Recognized, long Unclassified, long PendingReview, long Reviewed, int Groups);
public sealed record OverviewSnapshot(OverviewFilter Filter, TimeWindow EffectiveWindow, OverviewStats Stats,
    IReadOnlyList<TrendBucket> Trend, string Grain, IReadOnlyList<CountBreakdown> Categories,
    IReadOnlyList<CountBreakdown> GroupCounts, IReadOnlyList<CountBreakdown> Sources,
    IReadOnlyList<CountBreakdown> Reviews, IReadOnlyList<MessageRecord> Recent, DateTimeOffset GeneratedAt);

public sealed class OverviewAccumulator(OverviewFilter filter)
{
    private readonly Dictionary<DateOnly, long> _days = [];
    private readonly Dictionary<string, long> _categories = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OverviewFact> _groupDetails = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _sources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _reviews = new(StringComparer.Ordinal);
    private long _total, _recognized, _pending, _reviewed;
    public void Add(OverviewFact fact)
    {
        if (filter.Window is not null && !filter.Window.Contains(fact.At)) return;
        if (!filter.IncludeSynthetic && fact.Origin == MessageOrigin.Synthetic) return;
        if (!ConversationFilter.Matches(fact.Group,fact.GroupId,filter.Group,fact.ManualSessionId)) return;
        _total++;
        if (fact.Category is not null) { _recognized++; if (fact.Review == ReviewStatus.Unreviewed) _pending++; }
        if (fact.Review != ReviewStatus.Unreviewed) _reviewed++;
        Increment(_days, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fact.At, OverviewTime.Zone).Date));
        Increment(_categories, fact.Category ?? "未归类");
        string key=filter.Group.StartsWith("session:",StringComparison.Ordinal)?"session\0"+filter.Group.Substring(8,32):fact.ManualSessionId!=null?"session\0"+fact.ManualSessionId:fact.GroupId is null?"label\0"+fact.Group:"native\0"+fact.GroupId;Increment(_groups,key);
        if(!_groupDetails.TryGetValue(key,out var prior)||fact.At>prior.At||fact.At==prior.At&&string.CompareOrdinal(fact.Group,prior.Group)>0)_groupDetails[key]=fact;
        Increment(_sources, fact.Origin switch { MessageOrigin.ManualInput => "手动输入", MessageOrigin.Synthetic => "演示数据", MessageOrigin.ImportedText => "手动导入", MessageOrigin.WeChatGroup => "微信监控",MessageOrigin.WeChatPrivate=>"微信私聊", _ => "Windows通知" });
        Increment(_reviews, fact.Review switch { ReviewStatus.Confirmed => "人工确认", ReviewStatus.Corrected => "人工纠正", ReviewStatus.Returned => "人工退回", _ => "未复核" });
    }
    private static void Increment<T>(Dictionary<T, long> values, T key) where T : notnull => values[key] = values.GetValueOrDefault(key) + 1;
    private static CountBreakdown[] Sorted(Dictionary<string, long> values) => values.OrderByDescending(v => v.Value).ThenBy(v => v.Key, StringComparer.Ordinal).Select(v => new CountBreakdown(v.Key, v.Value)).ToArray();
    public OverviewSnapshot Finish(IReadOnlyList<MessageRecord> recent, DateTimeOffset now)
    {
        TimeWindow effective = filter.Window ?? (_days.Count == 0
            ? OverviewTime.Day(TimeZoneInfo.ConvertTime(now, OverviewTime.Zone).Date)
            : new(OverviewTime.Local(_days.Keys.Min().ToDateTime(TimeOnly.MinValue)), OverviewTime.Local(_days.Keys.Max().AddDays(1).ToDateTime(TimeOnly.MinValue))));
        effective.Validate();
        var (trend, grain) = BuildTrend(effective);
        return new(filter, effective, new(_total, _recognized, _total - _recognized, _pending, _reviewed,
            _groupDetails.Values.Count(g => g.GroupId!=null||g.Group != "未指定群组")), trend, grain, Sorted(_categories),_groups.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key,StringComparer.Ordinal).Select(x=>{var detail=_groupDetails[x.Key];return new CountBreakdown(detail.Group+(detail.GroupId!=null&&detail.Group!=detail.GroupId?" · "+detail.GroupId:""),x.Value){GroupId=detail.GroupId};}).ToArray(), Sorted(_sources), Sorted(_reviews), recent, now);
    }
    private (TrendBucket[] Trend, string Grain) BuildTrend(TimeWindow window)
    {
        var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(window.From, OverviewTime.Zone).Date);
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(window.Until.AddTicks(-1), OverviewTime.Zone).Date);
        int days = last.DayNumber - first.DayNumber + 1;
        string grain = days <= 45 ? "按日" : days <= 180 ? "每7天一组" : days <= 1827 ? "按自然月" : "按年度分组";
        var plans = new List<(DateOnly Start, DateOnly End, string Label)>();
        if (days <= 180)
        {
            int step = days <= 45 ? 1 : 7;
            for (var date = first; date <= last; date = date.AddDays(step))
            {
                var end = date.AddDays(step); if (end > last.AddDays(1)) end = last.AddDays(1);
                plans.Add((date, end, step == 1 ? date.ToString("MM-dd") : $"{date:MM-dd}—{end.AddDays(-1):MM-dd}"));
            }
        }
        else if (days <= 1827)
        {
            for (var date = new DateOnly(first.Year, first.Month, 1); date <= last; date = date.AddMonths(1))
                plans.Add((date, date.AddMonths(1), date.ToString("yyyy-MM")));
        }
        else
        {
            int step = Math.Max(1, (int)Math.Ceiling((last.Year - first.Year + 1) / 60d));
            for (int year = first.Year; year <= last.Year; year += step)
            {
                int endYear = Math.Min(year + step, last.Year + 1);
                plans.Add((new(year, 1, 1), new(endYear, 1, 1), step == 1 ? year.ToString() : $"{year}—{endYear - 1}"));
            }
        }
        var result = plans.Select(plan =>
        {
            var from = OverviewTime.Local(plan.Start.ToDateTime(TimeOnly.MinValue));
            var until = OverviewTime.Local(plan.End.ToDateTime(TimeOnly.MinValue));
            if (from < window.From) from = window.From;
            if (until > window.Until) until = window.Until;
            long count = _days.Where(d => d.Key >= plan.Start && d.Key < plan.End).Sum(d => d.Value);
            return new TrendBucket(from, until, plan.Label, count);
        }).ToArray();
        return (result, grain);
    }
}
