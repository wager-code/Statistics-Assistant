using MessageAssistant.Core;
using MessageAssistant.Storage;

internal static class OverviewTests
{
    internal static void Run(Action<string, Action> test, Action<bool, string> check, Action<Action> throws,
        Func<(MessageStore Store, MessageService Service)> fresh)
    {
        void C(bool value, string why = "Overview assertion failed") => check(value, why);
        DateTimeOffset anchor = new(2026, 10, 27, 3, 0, 0, TimeSpan.FromHours(8));
        TimeWindow today = OverviewTime.Preset(OverviewPeriod.Today, anchor)!;
        test("Configured market aliases are exact longest-prefix matches and do not infer from group names",()=>
        {
            foreach(var alias in new[]{"新澳门","新澳","新奥"}){var result=MessageClassification.Parse(alias+"特码07.19各20米",ParserConfiguration.Default);C(result.IsRecognized&&MessageClassification.Market(result)=="新澳门"&&result.Items.Sum(x=>x.Amount)==40);}
            foreach(var alias in new[]{"澳门","奥门","门"})C(MessageClassification.Market(MessageClassification.Parse(alias+"特码49/20",ParserConfiguration.Default))=="澳门");
            C(!MessageClassification.Parse("门口通知07各20米",ParserConfiguration.Default).IsRecognized);
            C(MessageClassification.Market(MessageClassification.Parse("07各20米",ParserConfiguration.Default))=="澳门");
            C(!MessageClassification.Parse("澳门特码01各10；新澳特码02各20",ParserConfiguration.Default).IsRecognized);
        });
        test("Unmarked numeric messages default to Macau per message while explicit markets and unknown text stay separate",()=>
        {
            foreach(string raw in new[]{"49/20","07.19各20米","11-23-35-47各20米","19号买5元","平特1-2尾各500","特码07各20","01各10；02各20"})
            {
                var parsed=MessageClassification.Parse(raw,ParserConfiguration.Default);
                C(parsed.IsRecognized&&MessageClassification.Market(parsed)=="澳门"&&parsed.SourceLabel!.StartsWith("澳门|"),raw);
            }
            C(MessageClassification.Play(MessageClassification.Parse("平特1-2尾各500",ParserConfiguration.Default))=="尾组");
            C(!MessageClassification.Parse("01.02各",ParserConfiguration.Default).IsRecognized);
            C(MessageClassification.Market(MessageClassification.Parse("测试普通消息",ParserConfiguration.Default))=="待确认");
            C(!MessageClassification.Parse("新澳01各10；02各20",ParserConfiguration.Default).IsRecognized,"unmarked segment is Macau, never inherits preceding New Macau");
            var (store,service)=fresh();
            service.Submit("新澳特码49/20","新澳门工作群",MessageOrigin.ManualInput);
            var row=service.Submit("49/30","新澳门工作群",MessageOrigin.ManualInput).Message;
            C(row.ClassificationMarket=="澳门","neither group name nor previous message overrides default");
            service.Import([new(1,"07各10米","混合群",null)]);
            var legacy=NumberAmountParser.Parse("19/5");
            var old=new MessageRecord("legacy-default","legacy-default","混合群","19/5",MessageOrigin.ManualInput,anchor,legacy,legacy);
            store.Add(old);
            var pending=service.Submit("人工待确认样本","混合群",MessageOrigin.ManualInput).Message;
            pending=service.ReviewStructured(pending.Id,pending.Revision,"待确认","特码",[new("01",99)],"保留明确待确认");
            var reopened=new MessageStore(store.DatabasePath);
            var filter=new OverviewFilter(null,"默认澳门",Market:"澳门");
            var board=reopened.GetOverviewWorkspace(filter);var exported=reopened.GetAuditSnapshot(filter);
            C(board.Numbers.NumberAmount==45&&exported.Records.Count==3&&exported.Records.All(x=>x.ClassificationMarket=="澳门"),"reopen, board and export use same default");
            C(NumberBoardCsv.Write(board.Numbers).Contains("彩种,\"澳门\""));
            C(AmountReportExport.Workbook(exported).Length>1000,"Excel export uses default-market snapshot");
            C(reopened.GetOverviewWorkspace(filter with{Market="新澳门"}).Numbers.NumberAmount==20);
            C(pending.ClassificationMarket=="待确认"&&NumberBoardPolicy.ExclusionReason(pending)!=null,"manual pending is never defaulted");
            var saved=reopened.Find(old.Id)!;
            C(saved.RawText==old.RawText&&saved.Automatic.SourceLabel is null&&saved.Current.SourceLabel is null&&saved.Revision==0&&reopened.History(old.Id).Count==0,"legacy record classification needs no destructive rewrite");
        });
        test("Parser settings survive reopen and only affect explicit new recognition",()=>
        {
            var (store,service)=fresh();var prior=service.Submit("新澳特码49/20","澳门工作群",MessageOrigin.ManualInput).Message;
            var changed=ParserConfiguration.Default with{Slash=false};store.SaveParsingConfiguration(changed);
            var reopened=new MessageStore(store.DatabasePath);C(!reopened.ParsingConfiguration().Slash);C(reopened.Find(prior.Id)!.Current.SourceLabel==prior.Current.SourceLabel&&reopened.Find(prior.Id)!.Current.Items.SequenceEqual(prior.Current.Items)&&reopened.Find(prior.Id)!.Revision==prior.Revision);
            C(!new MessageService(reopened).Preview("新澳特码49/20","群名").IsRecognized);
            throws(()=>store.SaveParsingConfiguration(ParserConfiguration.Default with{MacauAliases=["新澳"]}));
            C(store.ParsingConfiguration()==changed||!store.ParsingConfiguration().Slash);
        });
        test("Market scoped overview and exports use identical records with same numbers kept apart",()=>
        {
            var (store,service)=fresh();var a=service.Submit("澳门特码01各10","混合群",MessageOrigin.ManualInput).Message;var b=service.Submit("新澳特码01各20","混合群",MessageOrigin.ManualInput).Message;
            var filter=new OverviewFilter(null,"全部",Market:"新澳门",Play:"特码");var board=store.GetOverviewWorkspace(filter);var export=store.GetAuditSnapshot(filter);
            C(board.Numbers.NumberAmount==20&&board.Statistics.Stats.Total==1&&export.Records.Single().Id==b.Id);
            C(store.GetOverview(filter with{Market="澳门"}).Stats.Total==1&&store.GetOverviewWorkspace(filter with{Market="澳门"}).Numbers.NumberAmount==10);
            C(store.GetOverviewWorkspace(filter with{Market=""}).Numbers.NumberAmount==30);
        });
        test("Structured corrections preserve original and history, reject stale writes and keep unconfirmed amounts separate",()=>
        {
            var (store,service)=fresh();var before=service.Submit("待处理原文","合成群",MessageOrigin.ManualInput).Message;
            var after=service.ReviewStructured(before.Id,before.Revision,"新澳门","特码",[new("07",10),new("19",30)],"人工核对");
            C(after.RawText==before.RawText&&after.Automatic.Category==before.Automatic.Category&&store.History(after.Id).Count==1);
            C(store.GetOverviewWorkspace(new(null,"全部",Market:"新澳门")).Numbers.NumberAmount==40);
            throws(()=>service.ReviewStructured(before.Id,before.Revision,"澳门","特码",[new("01",1)],null));
            var pending=service.ReviewStructured(after.Id,after.Revision,"待确认","特码",[new("07",10)],"归属待确认");C(NumberBoardPolicy.ExclusionReason(pending)!=null);
        });
        MessageRecord Record(DateTimeOffset at, bool recognized = true, MessageOrigin origin = MessageOrigin.ManualInput,
            string group = "SYNTHETIC A", ReviewStatus review = ReviewStatus.Unreviewed, string? body = null)
        {
            var raw = body ?? "SYNTHETIC OVERVIEW " + Guid.NewGuid().ToString("N");
            var result = recognized ? NumberAmountParser.Parse("01各10") : Recognition.Unknown("SYNTHETIC unknown");
            return new(Guid.NewGuid().ToString("N"), TextIdentity.Fingerprint(group, raw, origin), group, raw, origin, at,
                result, result, review, ReviewedAt: review == ReviewStatus.Unreviewed ? null : at.AddDays(3));
        }
        test("Overview today uses Shanghai midnight rather than UTC date", () =>
        {
            C(today.From == DateTimeOffset.Parse("2026-10-26T16:00:00Z"));
            C(today.Until == DateTimeOffset.Parse("2026-10-27T16:00:00Z"));
            C(today.Contains(DateTimeOffset.Parse("2026-10-26T18:00:00Z")));
        });
        test("Overview seven and thirty days include today and zero-filled days", () =>
        {
            var seven = OverviewTime.Preset(OverviewPeriod.Last7Days, anchor)!;
            C(seven.From == OverviewTime.Local(new(2026, 10, 21)) && seven.Until == today.Until);
            C(OverviewTime.Preset(OverviewPeriod.Last30Days, anchor)!.From == OverviewTime.Local(new(2026, 9, 28)));
            var snapshot = new OverviewAccumulator(new(seven, "7天")).Finish([], anchor);
            C(snapshot.Trend.Count == 7 && snapshot.Trend.All(t => t.Count == 0));
        });
        test("Overview month presets respect calendar year boundaries and leap days", () =>
        {
            var january = OverviewTime.Preset(OverviewPeriod.PreviousMonth, new(2026, 1, 5, 0, 0, 0, TimeSpan.FromHours(8)))!;
            C(january.From == OverviewTime.Local(new(2025, 12, 1)) && january.Until == OverviewTime.Local(new(2026, 1, 1)));
            var february = OverviewTime.Preset(OverviewPeriod.ThisMonth, new(2024, 2, 29, 12, 0, 0, TimeSpan.FromHours(8)))!;
            C((february.Until - february.From).TotalDays == 29);
        });
        test("Overview selected date includes complete final day without next midnight", () =>
        {
            var selected = OverviewTime.Preset(OverviewPeriod.SingleDate, anchor, new DateTime(2026, 8, 15))!;
            C(selected.Contains(selected.From) && selected.Contains(selected.Until.AddTicks(-1)) && !selected.Contains(selected.Until));
            C(selected.From.Date == new DateTime(2026, 8, 15));
        });
        test("Natural weeks use Shanghai Mondays including Sunday and year boundaries", () =>
        {
            // UTC Sunday 16:00 is already Monday in Shanghai.
            var monday = OverviewTime.Preset(OverviewPeriod.ThisWeek, DateTimeOffset.Parse("2026-11-01T16:00:00Z"))!;
            C(monday.From == OverviewTime.Local(new(2026, 11, 2)) && monday.Until == OverviewTime.Local(new(2026, 11, 9)));
            var sunday = OverviewTime.Preset(OverviewPeriod.ThisWeek, OverviewTime.Local(new(2026, 11, 1, 23, 59, 59)))!;
            C(sunday.From == OverviewTime.Local(new(2026, 10, 26)) && sunday.Until == monday.From);
            var selected = OverviewTime.Preset(OverviewPeriod.SelectedWeek, anchor, new DateTime(2026, 1, 1))!;
            C(selected.From == OverviewTime.Local(new(2025, 12, 29)) && selected.Until == OverviewTime.Local(new(2026, 1, 5)));
            C(selected.Contains(selected.Until.AddTicks(-1)) && !selected.Contains(selected.Until));
            var previous = OverviewTime.Preset(OverviewPeriod.PreviousWeek, monday.From)!;
            C(previous == sunday);
        });
        test("Selected months are calendar months rather than rolling thirty days", () =>
        {
            var february = OverviewTime.Preset(OverviewPeriod.SelectedMonth, anchor, new DateTime(2024, 2, 29))!;
            C(february.From == OverviewTime.Local(new(2024, 2, 1)) && february.Until == OverviewTime.Local(new(2024, 3, 1)));
            var december = OverviewTime.Preset(OverviewPeriod.SelectedMonth, anchor, new DateTime(2025, 12, 31))!;
            C(december.Until == OverviewTime.Local(new(2026, 1, 1)));
            throws(() => OverviewTime.Preset(OverviewPeriod.SelectedWeek, anchor));
            throws(() => OverviewTime.Preset(OverviewPeriod.SelectedMonth, anchor));
        });
        test("Local daily records survive reopening and reconcile across day week month and export scopes", () =>
        {
            var (store, _) = fresh();
            var start = OverviewTime.Local(new(2026, 11, 1));
            var before = Record(start.AddTicks(-1));
            var first = Record(start);
            var last = Record(start.AddDays(1).AddTicks(-1));
            var after = Record(start.AddDays(1));
            store.AddBatch([before, first, last, after]);
            var reopened = new MessageStore(store.DatabasePath);
            var dayFilter = new OverviewFilter(OverviewTime.Day(start.Date), "2026-11-01");
            var day = reopened.GetOverviewWorkspace(dayFilter);
            C(day.Statistics.Stats.Total == 2 && day.Numbers.NumberAmount == 20, "midnight has exactly one owning day");
            C(reopened.Query(window: dayFilter.Window).Select(x => x.Id).ToHashSet().SetEquals(new[]{first.Id,last.Id}));
            var export = reopened.GetAuditSnapshot(dayFilter);
            C(export.Records.Count == 2 && export.Records.Select(x => x.Id).ToHashSet().SetEquals(day.Numbers.Keys.Select(x => x.Id)), "export shares daily IDs");
            foreach(var range in new[]{OverviewTime.Week(start.Date),OverviewTime.Month(start.Date)})
            {
                var scoped = reopened.GetOverviewWorkspace(new(range,"范围"));
                C(scoped.Statistics.Stats.Total == 3 && scoped.Numbers.NumberAmount == 30);
            }
            C(reopened.Stats().Total == 4, "viewing reports never removes earlier days");
        });
        test("Overview custom range includes ending minute and excludes following minute", () =>
        {
            var window = OverviewTime.Custom(new(2026, 10, 27), new(9, 0, 0), new(2026, 10, 27), new(18, 0, 0));
            C(window.Contains(OverviewTime.Local(new(2026, 10, 27, 18, 0, 59)).AddTicks(9999999)));
            C(!window.Contains(OverviewTime.Local(new(2026, 10, 27, 18, 1, 0))));
            C((OverviewTime.Custom(new(2026, 10, 27), new(9, 0, 0), new(2026, 10, 27), new(9, 0, 0)).Until
                - OverviewTime.Local(new(2026, 10, 27, 9, 0, 0))).TotalMinutes == 1);
        });
        test("Overview reversed dates invalid clock and empty window are rejected", () =>
        {
            throws(() => OverviewTime.Custom(new(2026, 10, 28), TimeSpan.Zero, new(2026, 10, 27), TimeSpan.Zero));
            throws(() => OverviewTime.Custom(new(2026, 10, 27), TimeSpan.FromDays(1), new(2026, 10, 27), TimeSpan.Zero));
            var (store, _) = fresh(); throws(() => store.Query(window: new(today.From, today.From)));
        });
        test("Overview SQL date source counts and drilldown use identical boundaries", () =>
        {
            var (store, _) = fresh();
            store.AddBatch([
                Record(today.From), Record(today.Until.AddTicks(-1), group: "SYNTHETIC B", review: ReviewStatus.Confirmed),
                Record(today.Until), Record(today.From.AddTicks(-1), false), Record(today.From.AddHours(8), false),
                Record(today.From.AddHours(10), origin: MessageOrigin.Synthetic)
            ]);
            var snapshot = store.GetOverview(new(today, "今天"));
            C(snapshot.Stats.Total == 3 && snapshot.Stats.Recognized == 2 && snapshot.Stats.Unclassified == 1);
            C(snapshot.Stats.PendingReview == 1 && snapshot.Stats.Reviewed == 1 && snapshot.Stats.Groups == 2);
            C(snapshot.Trend.Single().Count == 3 && snapshot.Recent.Count == 3);
            C(store.Query(window: today, includeSynthetic: false).Count == 3 && store.Stats(today, false).Total == 3);
            C(store.Query(window: today, includeSynthetic: false, pendingOnly: true).Count == 1);
        });
        test("Overview demo data is excluded unless explicitly enabled", () =>
        {
            var (store, _) = fresh(); store.AddBatch([Record(today.From), Record(today.From, origin: MessageOrigin.Synthetic)]);
            C(store.GetOverview(new(today, "今天")).Stats.Total == 1);
            var included = store.GetOverview(new(today, "今天", IncludeSynthetic: true));
            C(included.Stats.Total == 2 && included.Sources.Sum(s => s.Count) == 2 && included.Sources.Any(s => s.Label == "演示数据"));
        });
        test("Overview group and text filters do not leak other counts or recent rows", () =>
        {
            var (store, _) = fresh();
            store.AddBatch([Record(today.From, group: "SYNTHETIC Alpha", body: "SYNTHETIC UNIQUE"), Record(today.From, group: "SYNTHETIC Beta")]);
            var snapshot = store.GetOverview(new(today, "今天", Group: "alpha", Query: "UNIQUE"));
            C(snapshot.Stats.Total == 1 && snapshot.Recent.Single().GroupName == "SYNTHETIC Alpha");
            C(snapshot.GroupCounts.Single().Count == 1 && snapshot.Categories.Sum(c => c.Count) == 1);
        });
        test("Overview current review status is scoped by input time not later review time", () =>
        {
            var (store, _) = fresh(); store.Add(Record(today.From, review: ReviewStatus.Corrected));
            C(store.GetOverview(new(today, "今天")).Stats.Reviewed == 1);
            C(store.GetOverview(new(OverviewTime.Day(today.From.Date.AddDays(3)), "复核日期")).Stats.Total == 0);
        });
        test("Overview zero days remain present between observed days", () =>
        {
            var window = OverviewTime.Preset(OverviewPeriod.Last7Days, anchor)!;
            var accumulator = new OverviewAccumulator(new(window, "近7天"));
            accumulator.Add(new(window.From, "A", "类别", ReviewStatus.Unreviewed, MessageOrigin.ManualInput));
            accumulator.Add(new(window.Until.AddTicks(-1), "A", null, ReviewStatus.Returned, MessageOrigin.ManualInput));
            var snapshot = accumulator.Finish([], anchor);
            C(snapshot.Trend.Count == 7 && snapshot.Trend[0].Count == 1 && snapshot.Trend[6].Count == 1 && snapshot.Trend.Skip(1).Take(5).All(b => b.Count == 0));
        });
        test("Overview large time ranges aggregate truthfully and clip partial calendar buckets", () =>
        {
            var window = new TimeWindow(OverviewTime.Local(new(2024, 2, 10, 9, 0, 0)), OverviewTime.Local(new(2025, 11, 6, 10, 1, 0)));
            var accumulator = new OverviewAccumulator(new(window, "自定义"));
            accumulator.Add(new(window.From, "A", "类型", ReviewStatus.Unreviewed, MessageOrigin.ManualInput));
            accumulator.Add(new(window.Until.AddTicks(-1), "A", null, ReviewStatus.Unreviewed, MessageOrigin.ManualInput));
            var snapshot = accumulator.Finish([], anchor);
            C(snapshot.Grain == "按自然月" && snapshot.Trend[0].From == window.From && snapshot.Trend[^1].Until == window.Until);
            C(snapshot.Trend.Sum(t => t.Count) == 2 && snapshot.Trend.Count < 64);
        });
        test("Overview decades use bounded yearly groups without dropping records", () =>
        {
            var window = new TimeWindow(OverviewTime.Local(new(1960, 1, 1)), OverviewTime.Local(new(2027, 1, 1)));
            var accumulator = new OverviewAccumulator(new(window, "多年"));
            accumulator.Add(new(window.From, "A", "类型", ReviewStatus.Unreviewed, MessageOrigin.ManualInput));
            accumulator.Add(new(window.Until.AddTicks(-1), "A", "类型", ReviewStatus.Unreviewed, MessageOrigin.ManualInput));
            var snapshot = accumulator.Finish([], anchor); C(snapshot.Trend.Count <= 60 && snapshot.Trend.Sum(t => t.Count) == 2);
        });
        test("Overview totals cover all rows rather than the 500-row message list", () =>
        {
            var (store, _) = fresh(); store.AddBatch(Enumerable.Range(0, 601).Select(i => Record(today.From.AddMinutes(i))).ToArray());
            C(store.Query(window: today).Count == 500);
            var snapshot = store.GetOverview(new(today, "今天"));
            C(snapshot.Stats.Total == 601 && snapshot.Recent.Count == 6 && snapshot.Trend.Sum(b => b.Count) == 601);
        });
        test("Overview empty all-time range is a real zero state", () =>
        {
            var snapshot = new OverviewAccumulator(new(null, "全部时间")).Finish([], anchor);
            C(snapshot.Stats.Total == 0 && snapshot.Trend.Single().Count == 0 && snapshot.Filter.Window is null);
        });
        test("Overview all-time bounds follow matching stored dates", () =>
        {
            var (store, _) = fresh(); var at = OverviewTime.Local(new DateTime(2024, 3, 5, 9, 0, 0)); store.Add(Record(at));
            var snapshot = store.GetOverview(new(null, "全部时间"));
            C(snapshot.EffectiveWindow.From == OverviewTime.Day(at.Date).From && snapshot.EffectiveWindow.Until == OverviewTime.Day(at.Date).Until);
        });
        test("Overview cancellation fails without publishing misleading zero statistics", () =>
        {
            var (store, _) = fresh(); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            bool canceled = false; try { store.GetOverview(new(today, "今天"), cancellation.Token); } catch (OperationCanceledException) { canceled = true; }
            C(canceled);
        });
        test("Overview CSV contains count data and guards spreadsheet formula labels", () =>
        {
            var accumulator = new OverviewAccumulator(new(today, "今天"));
            accumulator.Add(new(today.From, "=SYNTHETIC_GROUP", "=SYNTHETIC_CATEGORY", ReviewStatus.Unreviewed, MessageOrigin.ManualInput));
            string csv = OverviewCsv.Write(accumulator.Finish([], anchor));
            C(csv.Contains("'=SYNTHETIC_GROUP") && csv.Contains("'=SYNTHETIC_CATEGORY") && csv.Contains("Asia/Shanghai"));
            C(csv.Contains("消息总数") && !csv.Contains("Amount") && !csv.Contains("RawText"));
            C(csv.Contains("+08:00") && csv.Contains("范围开始_上海_含"));
        });
    }
}
