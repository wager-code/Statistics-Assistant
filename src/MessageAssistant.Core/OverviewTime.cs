using System.Globalization;

namespace MessageAssistant.Core;

public enum OverviewPeriod { Today, Yesterday, Last7Days, ThisMonth, Last30Days, PreviousMonth, SingleDate, Custom, AllTime, ThisWeek, PreviousWeek, SelectedWeek, SelectedMonth }
public sealed record TimeWindow(DateTimeOffset From, DateTimeOffset Until)
{
    public bool Contains(DateTimeOffset instant) => instant >= From && instant < Until;
    public void Validate() { if (Until <= From) throw new ArgumentException("结束时间必须晚于开始时间。"); }
}
public static class OverviewTime
{
    public static TimeZoneInfo Zone { get; } = TimeZoneInfo.FindSystemTimeZoneById("China Standard Time");
    public static DateTimeOffset LocalNow => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone);
    public static DateTimeOffset Local(DateTime date)
    {
        date = DateTime.SpecifyKind(date, DateTimeKind.Unspecified);
        if (Zone.IsInvalidTime(date) || Zone.IsAmbiguousTime(date)) throw new ArgumentException("该本地时间涉及夏令时缺口或歧义，请选择其他时间。");
        return new DateTimeOffset(date, Zone.GetUtcOffset(date));
    }
    public static TimeWindow Day(DateTime date) => new(Local(date.Date), Local(date.Date.AddDays(1)));
    public static TimeWindow Week(DateTime date)
    {
        // Natural weeks run Monday 00:00 through the following Monday, exclusive.
        var monday = date.Date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
        return new(Local(monday), Local(monday.AddDays(7)));
    }
    public static TimeWindow Month(DateTime date)
    {
        var first = new DateTime(date.Year, date.Month, 1);
        return new(Local(first), Local(first.AddMonths(1)));
    }
    public static TimeWindow Custom(DateTime startDate, TimeSpan startTime, DateTime endDate, TimeSpan endTime)
    {
        if (startTime < TimeSpan.Zero || startTime >= TimeSpan.FromDays(1) || endTime < TimeSpan.Zero || endTime >= TimeSpan.FromDays(1))
            throw new ArgumentException("时间必须在 00:00–23:59 范围内。");
        var start = startDate.Date.AddMinutes(Math.Floor(startTime.TotalMinutes));
        var end = endDate.Date.AddMinutes(Math.Floor(endTime.TotalMinutes));
        if (end < start) throw new ArgumentException("结束日期/时间不能早于开始日期/时间。");
        // Include the selected ending minute; storage always uses [from, until).
        var window = new TimeWindow(Local(start), Local(end.AddMinutes(1)));
        window.Validate(); return window;
    }
    public static TimeWindow? Preset(OverviewPeriod period, DateTimeOffset now, DateTime? selectedDate = null)
    {
        var today = TimeZoneInfo.ConvertTime(now, Zone).Date;
        var month = new DateTime(today.Year, today.Month, 1);
        return period switch
        {
            OverviewPeriod.Today => Day(today),
            OverviewPeriod.Yesterday => Day(today.AddDays(-1)),
            OverviewPeriod.Last7Days => new(Local(today.AddDays(-6)), Local(today.AddDays(1))),
            OverviewPeriod.Last30Days => new(Local(today.AddDays(-29)), Local(today.AddDays(1))),
            OverviewPeriod.ThisWeek => Week(today),
            OverviewPeriod.PreviousWeek => Week(today.AddDays(-7)),
            OverviewPeriod.SelectedWeek => Week(selectedDate ?? throw new ArgumentException("请选择所需周中的一天。")),
            OverviewPeriod.SelectedMonth => Month(selectedDate ?? throw new ArgumentException("请选择所需月份中的一天。")),
            OverviewPeriod.ThisMonth => new(Local(month), Local(month.AddMonths(1))),
            OverviewPeriod.PreviousMonth => new(Local(month.AddMonths(-1)), Local(month)),
            OverviewPeriod.SingleDate => Day(selectedDate ?? today),
            OverviewPeriod.AllTime => null,
            _ => throw new ArgumentException("自定义时间段需要填写起止日期与时间。")
        };
    }
    public static string Describe(TimeWindow window)
    {
        var from = TimeZoneInfo.ConvertTime(window.From, Zone);
        var end = TimeZoneInfo.ConvertTime(window.Until.AddTicks(-1), Zone);
        return $"{from:yyyy-MM-dd HH:mm} — {end:yyyy-MM-dd HH:mm}（上海时间，含结束分钟）";
    }
    public static string Iso(DateTimeOffset date) => date.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
