using System.Globalization;
using System.Text;

namespace MessageAssistant.Core;

public static class OverviewCsv
{
    public static string Write(OverviewSnapshot snapshot)
    {
        var text = new StringBuilder();
        text.AppendLine("类型,项目,数量,统计时区,范围开始_上海_含,范围结束_上海_不含,分组开始_上海_含,分组结束_上海_不含");
        static string LocalIso(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, OverviewTime.Zone).ToString("O", CultureInfo.InvariantCulture);
        void Row(string type, string label, long count, DateTimeOffset? from = null, DateTimeOffset? until = null)
        {
            string[] cells = [type, label, count.ToString(CultureInfo.InvariantCulture), "Asia/Shanghai",
                LocalIso(snapshot.EffectiveWindow.From), LocalIso(snapshot.EffectiveWindow.Until), from is null ? "" : LocalIso(from.Value), until is null ? "" : LocalIso(until.Value)];
            text.AppendLine(string.Join(',', cells.Select(Escape)));
        }
        Row("汇总", "消息总数", snapshot.Stats.Total); Row("汇总", "已识别", snapshot.Stats.Recognized);
        Row("汇总", "未归类", snapshot.Stats.Unclassified); Row("汇总", "已识别待复核", snapshot.Stats.PendingReview);
        Row("汇总", "已复核消息", snapshot.Stats.Reviewed); Row("汇总", "涉及群组_不含未指定", snapshot.Stats.Groups);
        foreach (var bucket in snapshot.Trend) Row("消息趋势", bucket.Label, bucket.Count, bucket.From, bucket.Until);
        foreach (var item in snapshot.Categories) Row("分类", item.Label, item.Count);
        foreach (var item in snapshot.GroupCounts) Row("群组", item.Label, item.Count);
        foreach (var item in snapshot.Sources) Row("来源", item.Label, item.Count);
        foreach (var item in snapshot.Reviews) Row("当前复核状态", item.Label, item.Count);
        return text.ToString();
    }
    private static string Escape(string value)
    {
        if (value.TrimStart() is { Length: > 0 } trimmed && "=+-@".Contains(trimmed[0])) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
