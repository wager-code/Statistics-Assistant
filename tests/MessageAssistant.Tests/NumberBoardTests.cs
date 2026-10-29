using MessageAssistant.Core;
using MessageAssistant.Storage;

internal static class NumberBoardTests
{
    internal static void Run(Action<string, Action> test, Action<bool, string> check, Action<Action> throws,
        Func<(MessageStore Store, MessageService Service)> fresh)
    {
        void C(bool value, string why = "Number board assertion failed") => check(value, why);
        var all = new OverviewFilter(null, "全部时间", IncludeSynthetic: true);
        MessageRecord Add(MessageService service, string raw, string group = "SYNTHETIC BOARD") => service.Submit(raw, group, MessageOrigin.Synthetic).Message;
        test("Reference screenshot exact 49 cells and 160 yuan", () =>
        {
            var (store, service) = fresh(); Add(service, "07.19.31.43各三十"); Add(service, "07.19各20");
            var w = store.GetOverviewWorkspace(all); var b = w.Numbers;
            C(b.Numbers.Count == 49 && b.Numbers[6].Amount == 50 && b.Numbers[18].Amount == 50);
            C(b.Numbers[30].Amount == 30 && b.Numbers[42].Amount == 30 && b.NumberAmount == 160 && b.TailAmount == 0);
            C(w.Statistics.Stats.Total == 2 && b.IncludedMessages == 2 && b.Numbers.Count(n => n.Amount == 0) == 45);
        });
        test("Same fingerprint does not double count and input group stays distinct", () =>
        {
            var (store, service) = fresh(); Add(service, "01各10"); Add(service, "01各10");
            C(store.GetOverviewWorkspace(all).Numbers.NumberAmount == 10);
            Add(service, "01各10", "SYNTHETIC OTHER"); C(store.GetOverviewWorkspace(all).Numbers.NumberAmount == 20);
        });
        test("Decimal addition is exact and CSV contains totals and all 49 numbers", () =>
        {
            var (store, service) = fresh(); Add(service, "01各0.1"); Add(service, "01各0.2");
            var b = store.GetOverviewWorkspace(all).Numbers; var csv = NumberBoardCsv.Write(b);
            C(b.NumberAmount == 0.3m && csv.Contains("号码,01,0.3\r\n") && csv.Contains("号码,49,0\r\n") && csv.Contains("合计,号码金额,0.3"));
        });
        test("Tail amounts stay separate and never populate concrete number grid", () =>
        {
            var (store, service) = fresh(); Add(service, "平特1-2尾各500"); Add(service, "11各30");
            var b = store.GetOverviewWorkspace(all).Numbers;
            C(b.NumberAmount == 30 && b.TailAmount == 1000 && b.CombinedAmount == 1030);
            C(b.Numbers[0].Amount == 0 && b.Numbers[1].Amount == 0 && b.Tails[1].Amount == 500 && b.Tails[2].Amount == 500);
            C(NumberBoardCsv.Write(b).Contains("尾组,1尾组,500"));
        });
        test("Unknown keyword-only and invalid full messages remain visible without totals", () =>
        {
            var (store, service) = fresh(); Add(service, "SYNTHETIC 未知"); Add(service, "SYNTHETIC 会议"); Add(service, "01.50各10");
            var b = store.GetOverviewWorkspace(all).Numbers;
            C(b.NumberAmount == 0 && b.IncludedMessages == 0 && b.ExcludedMessages == 3 && b.Recent.Count == 3);
        });
        test("Current correction replaces automatic amount and undo restores it", () =>
        {
            var (store, service) = fresh(); var m = Add(service, "01各10");
            service.Review(m.Id, ReviewStatus.Corrected, "号码", "02", "30", null, false);
            var b = store.GetOverviewWorkspace(all).Numbers;
            C(b.NumberAmount == 30 && b.Numbers[0].Amount == 0 && b.Numbers[1].Amount == 30 && store.Find(m.Id)!.Automatic.Items[0].Amount == 10);
            service.UndoReview(m.Id); C(store.GetOverviewWorkspace(all).Numbers.NumberAmount == 10);
            service.Review(m.Id, ReviewStatus.Returned, null, "", "", null, false);
            C(store.GetOverviewWorkspace(all).Numbers.NumberAmount == 0);
        });
        test("Repeated identifiers need explicit review before amount is counted", () =>
        {
            var (store, service) = fresh(); var m = Add(service, "01.1各10");
            C(store.GetOverviewWorkspace(all).Numbers.NumberAmount == 0);
            service.Review(m.Id, ReviewStatus.Confirmed, null, "", "", null, false);
            C(store.GetOverviewWorkspace(all).Numbers.NumberAmount == 20);
        });
        test("Legacy invalid range enum precision and excessive amount fail closed", () =>
        {
            var (store, service) = fresh(); var m = Add(service, "01各10");
            foreach (var item in new NumberAmount[] { new("50",10), new("0",10), new("01",decimal.MaxValue), new("01",0.001m), new("01",10,(TargetKind)99) })
            {
                var b = new NumberBoardAccumulator(all); b.Add(m with { Current = m.Current with { Items = [item] } });
                C(b.Finish().NumberAmount == 0 && b.Finish().ExcludedMessages == 1);
            }
        });
        test("Date group and synthetic filters match counts and money boundaries", () =>
        {
            var (store, service) = fresh(); var m = Add(service, "01各10"); var start = m.CreatedAt;
            var atEnd = Add(service, "01各20", "SYNTHETIC OTHER");
            var end = start.AddDays(1); store.Add(atEnd with { Id = "SYNTHETIC END", Fingerprint = "SYNTHETIC END", CreatedAt = end });
            var f = all with { Window = new(start, end), Group = "SYNTHETIC BOARD" };
            var w = store.GetOverviewWorkspace(f); C(w.Statistics.Stats.Total == 1 && w.Numbers.NumberAmount == 10);
            C(store.GetOverviewWorkspace(all with { IncludeSynthetic = false }).Numbers.NumberAmount == 0);
            var until = store.GetOverviewWorkspace(all with { Window = new(start.AddHours(-1), start) });
            C(until.Numbers.NumberAmount == 0 && until.Statistics.Stats.Total == 0);
        });
        test("Amount snapshot aggregates more than list limits and retains all deletion keys", () =>
        {
            var (store, service) = fresh(); var template = Add(service, "01各10");
            store.AddBatch(Enumerable.Range(0, 600).Select(i => template with { Id = "SYNTHETIC " + i, Fingerprint = "SYNTHETIC " + i }).ToArray());
            var w = store.GetOverviewWorkspace(all);
            C(w.Numbers.NumberAmount == 6010 && w.Numbers.Recent.Count == 100 && w.Numbers.Keys.Count == 601 && w.Statistics.Stats.Total == 601);
        });
        test("One-record deletion recomputes amount and clears review and memory", () =>
        {
            var (store, service) = fresh(); var m = Add(service, "07.19.31.43各三十"); Add(service, "07.19各20");
            m = service.Review(m.Id, ReviewStatus.Confirmed, null, "", "", null, true);
            C(store.History(m.Id).Count == 1 && store.Memories().Count == 1);
            C(store.DeleteRecords([new(m.Id, m.Revision)]) == 1 && store.GetOverviewWorkspace(all).Numbers.NumberAmount == 40);
            C(store.History(m.Id).Count == 0 && store.Memories().Count == 0);
            store.DeleteRecords(store.GetOverviewWorkspace(all).Numbers.Keys); C(store.Stats().Total == 0);
        });
        test("Deletion uses approved IDs revisions atomically preserving new out-of-snapshot rows", () =>
        {
            var (store, service) = fresh(); var a = Add(service, "01各10"); var b = Add(service, "02各20");
            var keys = store.GetOverviewWorkspace(all).Numbers.Keys;
            service.Review(a.Id, ReviewStatus.Confirmed, null, "", "", null, false);
            throws(() => store.DeleteRecords(keys)); C(store.Stats().Total == 2 && store.Find(b.Id) is not null);
            keys = store.GetOverviewWorkspace(all).Numbers.Keys; var newer = Add(service, "03各30");
            store.DeleteRecords(keys); C(store.Stats().Total == 1 && store.Find(newer.Id) is not null);
            throws(() => store.DeleteRecords([new(newer.Id,0),new(newer.Id,0)])); C(store.Stats().Total == 1);
        });
        test("Accumulator ignores duplicate record ID and CSV sanitizes scope formula", () =>
        {
            var (_, service) = fresh(); var m = Add(service, "01各10");
            var b = new NumberBoardAccumulator(all with { Label = "=SYNTHETIC" }); b.Add(m); b.Add(m);
            C(b.Finish().NumberAmount == 10 && b.Finish().Keys.Count == 1 && NumberBoardCsv.Write(b.Finish()).Contains("\"'=SYNTHETIC"));
        });
    }
}
