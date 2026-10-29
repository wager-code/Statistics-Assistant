using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using MessageAssistant.Core;
using MessageAssistant.Storage;

internal static class MarketWorkbookTests
{
    internal static void Run(Action<string, Action> test, Action<bool, string> check, Action<Action> throws,
        Func<(MessageStore Store, MessageService Service)> fresh)
    {
        void C(bool value, string why = "Market/workbook assertion failed") => check(value, why);
        var all = new OverviewFilter(null, "全部时间", IncludeSynthetic: true);
        MessageRecord Add(MessageService service, string raw, string group = "SYNTHETIC MARKET")
            => service.Submit(raw, group, MessageOrigin.Synthetic).Message;
        NumberBoardPartition Find(NumberBoardSnapshot b, BetMarket market, BetPlay play)
            => b.Partitions.Single(p => p.Context == new BetContext(market, play));

        test("Unlabelled numeric messages default to Macau flat, explicit 特 selects special", () =>
        {
            foreach (var raw in new[] { "07.19各三十", "门，07.19各三十", "澳门07.19各三十", "老澳门平码07.19各三十" })
            {
                var r = NumberAmountParser.Parse(raw);
                C(r.IsRecognized && r.Market == BetMarket.Macau && r.Play == BetPlay.Flat);
            }
            foreach (var raw in new[] { "特07.19各30", "澳门特码：07.19各30", "门特07.19各30" })
            {
                var r = NumberAmountParser.Parse(raw);
                C(r.IsRecognized && r.Market == BetMarket.Macau && r.Play == BetPlay.Special);
            }
        });
        test("Longest market and play prefixes distinguish 新澳门 and 平特 including traditional text", () =>
        {
            foreach (var raw in new[] { "新澳门特07各10", "新澳門特碼：07各10", "新澳\n特07各10" })
            {
                var r = NumberAmountParser.Parse(raw);
                C(r.IsRecognized && r.Market == BetMarket.NewMacau && r.Play == BetPlay.Special);
            }
            var tail = NumberAmountParser.Parse("香港，平特1-2尾各500");
            C(tail.IsRecognized && tail.Market == BetMarket.HongKong && tail.Play == BetPlay.FlatSpecial
                && tail.Items.Sum(i => i.Amount) == 1000 && tail.Items.All(i => i.Kind == TargetKind.TailGroup));
            var flat = NumberAmountParser.Parse("新澳门07各10");
            C(flat.IsRecognized && flat.Play == BetPlay.Flat);
        });
        test("Unsupported mixed markets, zodiac and position plays do not become numeric bets", () =>
        {
            var (store, service) = fresh();
            foreach (var raw in new[] { "新澳07各10，澳门19各20", "特肖牛1000", "牛猪鼠三连50", "正码特07各10", "9不中200", "平码07各10取消" })
                C(!Add(service, raw).Current.IsRecognized, raw);
            var b = store.GetOverviewWorkspace(all).Numbers;
            C(b.NumberAmount == 0 && b.IncludedMessages == 0 && b.ExcludedMessages == 6);
        });
        test("Macau flat and special and New Macau and Hong Kong never share a displayed partition", () =>
        {
            var (store, service) = fresh();
            Add(service, "07各30"); Add(service, "特07各100"); Add(service, "新澳特07各200"); Add(service, "香港特07各400");
            Add(service, "平特1-2尾各500");
            var b = store.GetOverviewWorkspace(all).Numbers;
            C(Find(b, BetMarket.Macau, BetPlay.Flat).Numbers[6].Amount == 30);
            C(Find(b, BetMarket.Macau, BetPlay.Special).Numbers[6].Amount == 100);
            C(Find(b, BetMarket.NewMacau, BetPlay.Special).Numbers[6].Amount == 200);
            C(Find(b, BetMarket.HongKong, BetPlay.Special).Numbers[6].Amount == 400);
            C(Find(b, BetMarket.Macau, BetPlay.FlatSpecial).NumberAmount == 0);
            C(Find(b, BetMarket.Macau, BetPlay.FlatSpecial).TailAmount == 1000);
            C(b.NumberAmount == 730 && b.TailAmount == 1000 && b.CombinedAmount == 1730);
            C(b.Partitions.Sum(p => p.CombinedAmount) == b.CombinedAmount);
        });
        test("Legacy source labels infer market and play without mutating historical recognition", () =>
        {
            var (_, service) = fresh(); var m = Add(service, "新澳特07各10");
            m = m with { Current = m.Current with { Market = null, Play = null } };
            var json = JsonSerializer.Serialize(m, AssistantJson.Options);
            var restored = JsonSerializer.Deserialize<MessageRecord>(json, AssistantJson.Options)!;
            var b = new NumberBoardAccumulator(all); b.Add(restored);
            C(Find(b.Finish(), BetMarket.NewMacau, BetPlay.Special).NumberAmount == 10);
            C(restored.Current.Market is null && restored.Current.Play is null);
        });
        test("Correcting market and play moves money, preserves raw automatic and undo restores classification", () =>
        {
            var (store, service) = fresh(); var m = Add(service, "新澳特07各10");
            service.Review(m.Id, ReviewStatus.Corrected, "号码", "07", "20", null, false,
                market: BetMarket.Macau, play: BetPlay.Flat);
            var b = store.GetOverviewWorkspace(all).Numbers;
            C(Find(b, BetMarket.Macau, BetPlay.Flat).NumberAmount == 20
                && Find(b, BetMarket.NewMacau, BetPlay.Special).NumberAmount == 0);
            C(store.Find(m.Id)!.Automatic.Market == BetMarket.NewMacau && store.Find(m.Id)!.RawText == m.RawText);
            service.UndoReview(m.Id); b = store.GetOverviewWorkspace(all).Numbers;
            C(Find(b, BetMarket.NewMacau, BetPlay.Special).NumberAmount == 10);
            throws(() => service.Review(m.Id, ReviewStatus.Corrected, "号码", "07", "20", null, false, market: (BetMarket)999));
        });
        test("Amount-only correction retains explicit market play including flat-special tails", () =>
        {
            var (store, service) = fresh(); var m = Add(service, "新澳特07各10");
            C(service.Review(m.Id, ReviewStatus.Corrected, "号码", "07", "20", null, false).Current.Play == BetPlay.Special);
            var t = Add(service, "香港平特1尾各500");
            var corrected = service.Review(t.Id, ReviewStatus.Corrected, "尾组", "1", "600", null, false, TargetKind.TailGroup);
            C(corrected.Current.Market == BetMarket.HongKong && corrected.Current.Play == BetPlay.FlatSpecial);
        });
        test("Workbook exports full scoped messages beyond 100 UI rows with separate market sheets and numeric money", () =>
        {
            var (store, service) = fresh(); var template = Add(service, "07各0.1");
            store.AddBatch(Enumerable.Range(0, 105).Select(i => template with { Id = "EXPORT " + i, Fingerprint = "EXPORT " + i }).ToArray());
            Add(service, "新澳特01各20");
            Add(service, "未知SYNTHETIC消息"); Add(service, "香港特49各30", "SYNTHETIC OTHER");
            var b = store.GetOverviewWorkspace(all with { Group = "SYNTHETIC MARKET" }).Numbers;
            C(b.Recent.Count == 100 && b.ExportRows.Count == 108);
            using var zip = new ZipArchive(new MemoryStream(NumberBoardWorkbook.Write(b)), ZipArchiveMode.Read);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XDocument Doc(string path) { using var stream = zip.GetEntry(path)!.Open(); return XDocument.Load(stream); }
            foreach (var entry in zip.Entries)
                if (entry.FullName.EndsWith(".xml", StringComparison.Ordinal) || entry.FullName.EndsWith(".rels", StringComparison.Ordinal))
                    using (var stream = entry.Open()) XDocument.Load(stream);
            var names = Doc("xl/workbook.xml").Descendants(ns + "sheet").Select(e => (string?)e.Attribute("name")).ToArray();
            C(names.SequenceEqual(["说明", "分类汇总", "澳门", "新澳门", "香港", "尾组汇总", "消息明细"]));
            var messages = Doc("xl/worksheets/sheet7.xml");
            C(messages.Descendants(ns + "row").Count() == 109);
            C(!messages.ToString().Contains("SYNTHETIC OTHER", StringComparison.Ordinal));
            var macau = Doc("xl/worksheets/sheet3.xml");
            C(macau.Descendants(ns + "c").Single(e => (string?)e.Attribute("r") == "A2").Element(ns + "is")!.Value == "01");
            var money = macau.Descendants(ns + "c").Single(e => (string?)e.Attribute("r") == "B8");
            C(money.Element(ns + "v")!.Value == "10.6" && money.Attribute("t") is null);
            var newMacau = Doc("xl/worksheets/sheet4.xml");
            C(newMacau.Descendants(ns + "c").Single(e => (string?)e.Attribute("r") == "C2").Element(ns + "v")!.Value == "20");
        });
        test("Untrusted formula-like text is literal, full raw text survives split and invalid XML is visible", () =>
        {
            var (_, service) = fresh(); var m = Add(service, "07各10");
            string raw = "=HYPERLINK(\"https://example.invalid\",\"SYNTHETIC\")" + new string('甲', 32000) + "\U0001F600\u0001末尾";
            m = m with { RawText = raw, GroupName = "=SYNTHETIC GROUP" };
            var accumulator = new NumberBoardAccumulator(all); accumulator.Add(m);
            using var zip = new ZipArchive(new MemoryStream(NumberBoardWorkbook.Write(accumulator.Finish())));
            using var stream = zip.GetEntry("xl/worksheets/sheet7.xml")!.Open();
            var doc = XDocument.Load(stream);
            XNamespace ns = doc.Root!.Name.Namespace;
            C(!doc.Descendants(ns + "f").Any());
            var row = doc.Descendants(ns + "row").Last();
            string Text(string reference) => row.Elements(ns + "c").Single(c => (string?)c.Attribute("r") == reference).Element(ns + "is")!.Value;
            C(Text("K2") + Text("L2") == raw.Replace("\u0001", "\\u0001", StringComparison.Ordinal));
            C(row.Elements(ns + "c").Where(c => (string?)c.Attribute("r") is "C2" or "K2" or "L2").All(c => (string?)c.Attribute("t") == "inlineStr"));
        });
        test("CSV includes explicit classification and workbook refuses a truncated snapshot", () =>
        {
            var (store, service) = fresh(); Add(service, "07各10"); Add(service, "新澳特07各20");
            var b = store.GetOverviewWorkspace(all).Numbers;
            var csv = NumberBoardCsv.Write(b);
            C(csv.Contains("澳门,平码,号码,07,10\r\n") && csv.Contains("新澳门,特码,号码,07,20\r\n"));
            throws(() => NumberBoardWorkbook.Write(b with { ExportRows = b.ExportRows.Take(1).ToArray() }));
        });
    }
}

