using System.Text.Json;
using MessageAssistant.Core;
using MessageAssistant.Storage;

if (args.Length == 3 && args[0] == "--backup-db")
{
    string sourcePath = Path.GetFullPath(args[1]), targetPath = Path.GetFullPath(args[2]);
    if (!File.Exists(sourcePath) || File.Exists(targetPath)) throw new InvalidOperationException("Source must exist and destination must not exist.");
    Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
    using var source = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
    using var target = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = targetPath, Pooling = false }.ToString());
    source.Open(); target.Open(); source.BackupDatabase(target);
    foreach (var table in new[] { "Messages", "Rules", "Memories", "Reviews" })
    {
        using var sourceCheck = source.CreateCommand(); using var targetCheck = target.CreateCommand();
        sourceCheck.CommandText = "SELECT COUNT(*) FROM " + table;
        targetCheck.CommandText = "SELECT COUNT(*) FROM " + table;
        if (!Equals(sourceCheck.ExecuteScalar(), targetCheck.ExecuteScalar())) throw new InvalidDataException("Backup count mismatch: " + table);
    }
    Console.WriteLine(JsonSerializer.Serialize(new { Success = true, Method = "SQLite online backup", Destination = targetPath, SourceModified = false, TablesVerified = 4 }));
    return 0;
}

if (args.Contains("--parse-lines-stdin"))
{
    Console.InputEncoding = new System.Text.UTF8Encoding(false); Console.OutputEncoding = new System.Text.UTF8Encoding(false);
    var results = Console.In.ReadToEnd().Replace("\r\n", "\n").Split('\n').Where(l => !string.IsNullOrWhiteSpace(l))
        .Select((line, index) => new { Line = index + 1, Result = NumberAmountParser.Parse(line) }).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(new { Source = "UserProvidedManualTest", LineCount = results.Length,
        Recognized = results.Count(r => r.Result.IsRecognized), Rows = results, AggregateAmountCalculated = false }, AssistantJson.Options));
    return results.All(r => r.Result.IsRecognized) ? 0 : 1;
}
if (args.Contains("--parse-stdin"))
{
    Console.InputEncoding = new System.Text.UTF8Encoding(false);
    Console.OutputEncoding = new System.Text.UTF8Encoding(false);
    var parsed = NumberAmountParser.Parse(Console.In.ReadToEnd());
    Console.WriteLine(JsonSerializer.Serialize(new { Source = "UserProvidedManualTest", Recognized = parsed.IsRecognized,
        parsed.Category, ItemCount = parsed.Items.Length, Items = parsed.Items, parsed.Evidence, parsed.Warnings,
        AggregateAmountCalculated = false }, AssistantJson.Options));
    return parsed.IsRecognized ? 0 : 1;
}

int passed = 0, failed = 0;
void Check(bool condition, string why = "Assertion failed") { if (!condition) throw new Exception(why); }
void Test(string name, Action action)
{
    try { action(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
}
void Throws(Action action)
{
    bool threw = false; try { action(); } catch (ArgumentException) { threw = true; } catch (InvalidOperationException) { threw = true; } catch (System.Data.Common.DbException) { threw = true; }
    Check(threw);
}
using var testScratch=TestScratch.Open();
var scratchRoot=testScratch.DirectoryPath;
(MessageStore store, MessageService service) Fresh()
{
    var store = new MessageStore(Path.Combine(scratchRoot, Guid.NewGuid().ToString("N") + ".db"));
    return (store, new(store));
}
MessageRecord Synthetic(MessageService service, string text = "01.02.03.各\n310", string group = "SYNTHETIC GROUP")
    => service.Submit(text, group, MessageOrigin.Synthetic).Message;
var engine = new RuleEngine();

Test("Whole message parses newline after 各; 310 must never become 30", () =>
{
    var parsed = NumberAmountParser.Parse("01.02.03.各\n310");
    Check(parsed.Items.Length == 3 && parsed.Items.All(i => i.Amount == 310m));
    Check(parsed.Items[0].Number == "01");
});
Test("Amount follows original; decimal and currency suffix are exact", () =>
{
    Check(NumberAmountParser.Parse("01 02 各30").Items.All(i => i.Amount == 30m));
    Check(NumberAmountParser.Parse("01,02各3.10元").Items.All(i => i.Amount == 3.10m));
});
Test("Leading zero identifiers and original order preserved", () =>
{
    Check(NumberAmountParser.Parse("09.01.003各10").Items.Select(i => i.Number).SequenceEqual(["09", "01", "003"]));
});
Test("Whitespace Chinese punctuation and full-width normalized", () =>
{
    var result = NumberAmountParser.Parse("０１，０２、０３；０４\n０５各\n３１０元");
    Check(result.Items.Length == 5 && result.Items.All(i => i.Amount == 310));
});
Test("Concrete numbers are restricted to 1 through 49 without partial extraction", () =>
{
    foreach (var raw in new[] { "00 01各10", "01 50各10", "120各10" }) Check(!NumberAmountParser.Parse(raw).IsRecognized);
    Check(NumberAmountParser.Parse("01 49各10").Items.Length == 2);
});
Test("Duplicate numeric identifiers preserved and warned", () =>
{
    var result = NumberAmountParser.Parse("01 1 02各10");
    Check(result.Items.Length == 3 && result.Warnings.Length == 1);
});
Test("Incomplete ambiguous or unseparated amount blocks never partially extracted", () =>
{
    foreach (var text in new[] { "01.02各", "各310", "01.02各30或310", "01各30 02各40", "说明：01.02各310", "01.02各310 总计620", "01.02 310", "01.02各1.234", "01.02各-10", "01.02各0" })
        Check(!NumberAmountParser.Parse(text).IsRecognized, text);
});
Test("Explicit multiline and semicolon blocks preserve each original amount",()=>{foreach(string text in new[]{"01各30\n02各40","01各30；02各40","01各30;02各40"}){var r=NumberAmountParser.Parse(text);Check(r.IsRecognized&&r.Items.Length==2&&r.Items[0].Amount==30&&r.Items[1].Amount==40);}});
Test("One unknown segment keeps entire message unclassified",()=>{foreach(string text in new[]{"01各30\n普通文字","01各30\n50各40","01各30\n02各-1"})Check(!NumberAmountParser.Parse(text).IsRecognized);});
Test("Mixed source labels are never flattened into one category",()=>Check(!NumberAmountParser.Parse("门特01各10\n平特02各20").IsRecognized));
Test("Tail groups and numbers remain distinct in multiple blocks",()=>{var r=NumberAmountParser.Parse("01各10\n1尾各20");Check(r.Items.Count(x=>x.Kind==TargetKind.Number)==1&&r.Items.Count(x=>x.Kind==TargetKind.TailGroup)==1);});
Test("Repeated targets across blocks are retained with warning",()=>{var r=NumberAmountParser.Parse("01各10\n01各20");Check(r.Items.Length==2&&r.Items.Sum(x=>x.Amount)==30&&r.Warnings.Any(x=>x.Contains("重复")));});
Test("Multiline message uses common board and review pipeline",()=>{var(store,service)=Fresh();var record=service.Submit("01各10\n02各20","SYNTHETIC",MessageOrigin.Synthetic).Message;var board=store.GetOverviewWorkspace(new(null,"All",IncludeSynthetic:true));Check(record.IsRecognized&&board.Numbers.NumberAmount==30&&store.Stats().Total==1);});
Test("Oversized amount, identifiers, text and item counts remain unclassified", () =>
{
    Check(!NumberAmountParser.Parse("01各1000000000").IsRecognized);
    Check(!NumberAmountParser.Parse("12345各10").IsRecognized);
    Check(!NumberAmountParser.Parse(new string('1', 32769)).IsRecognized);
    Check(!NumberAmountParser.Parse(string.Join(" ", Enumerable.Repeat("01", 501)) + "各10").IsRecognized);
});
Test("Keyword category has matched terms and explanation", () =>
{
    var result = engine.Recognize("SYNTHETIC 项目开会", "A", MessageOrigin.Synthetic,
        [new("a", "meeting rule", "会议", ["开会"])], []);
    Check(result.Category == "会议" && result.Keywords.SequenceEqual(["开会"]) && result.Evidence.Contains("meeting rule"));
});
Test("Conflicting categories fail to unclassified", () =>
{
    var result = engine.Recognize("SYNTHETIC 会议附件", "A", MessageOrigin.Synthetic,
        [new("a", "a", "会议", ["会议"]), new("b", "b", "资料", ["附件"])], []);
    Check(!result.IsRecognized && result.Evidence.Contains("多个"));
});
Test("Disabled and differently scoped rules do not match", () =>
{
    var rules = new[] { new KeywordRule("a", "a", "A", ["hello"], Enabled: false), new KeywordRule("b", "b", "B", ["hello"], "OTHER") };
    Check(!engine.Recognize("SYNTHETIC hello", "A", MessageOrigin.Synthetic, rules, []).IsRecognized);
});
Test("Malformed numeric messages cannot pass broad keyword rules", () =>
{
    var result = engine.Recognize("01 02 各30或40", "A", MessageOrigin.Synthetic, [new("a", "a", "numbers", ["各"])], []);
    Check(!result.IsRecognized);
});
Test("SQLite saves original and normalized dedup respects group/source", () =>
{
    var (store, service) = Fresh();
    var first = service.Submit("01.02.各\r\n310", "A", MessageOrigin.Synthetic);
    var duplicate = service.Submit("01.02.各\n310", "A", MessageOrigin.Synthetic);
    Check(duplicate.Duplicate && first.Message.RawText == "01.02.各\r\n310");
    service.Submit("01.02.各\n310", "B", MessageOrigin.Synthetic);
    service.Submit("01.02.各\n310", "A", MessageOrigin.ManualInput);
    Check(store.Stats().Total == 3);
});
Test("Unknown messages persist instead of being dropped", () =>
{
    var (store, service) = Fresh(); var message = Synthetic(service, "SYNTHETIC unknown wording");
    Check(store.Stats().Unclassified == 1 && store.Find(message.Id)!.RawText == "SYNTHETIC unknown wording");
});
Test("Empty or too long input rejected and no fake notification source", () =>
{
    var (store, service) = Fresh(); Throws(() => service.Submit(" ", "A", MessageOrigin.Synthetic));
    Throws(() => service.Submit(new string('a', 32769), "A", MessageOrigin.Synthetic));
    Throws(() => service.Submit("01各10", "A", MessageOrigin.WindowsNotification));
    Check(store.Stats().Total == 0);
});
Test("Human confirmation independent from machine classification", () =>
{
    var (store, service) = Fresh(); var message = Synthetic(service);
    Check(store.Stats().PendingReview == 1);
    service.Review(message.Id, ReviewStatus.Confirmed, null, null, null, "SYNTHETIC checked", false);
    Check(store.Stats().Recognized == 1 && store.Stats().PendingReview == 0 && store.History(message.Id).Count == 1);
});
Test("Correction preserves raw original auto fields and full audit", () =>
{
    var (store, service) = Fresh(); var original = Synthetic(service);
    var corrected = service.Review(original.Id, ReviewStatus.Corrected, "号码与单项金额", "01 02 03", "30", "SYNTHETIC correction", true);
    Check(corrected.Current.Items.All(i => i.Amount == 30) && corrected.Automatic.Items.All(i => i.Amount == 310));
    Check(corrected.RawText == original.RawText && store.History(original.Id)[0].Before.Items[0].Amount == 310);
    Check(store.Memories().Count == 1 && store.History(original.Id)[0].Remembered);
});
Test("Human experience applies only exact normalized text group and source", () =>
{
    var (store, service) = Fresh(); var original = Synthetic(service);
    service.Review(original.Id, ReviewStatus.Corrected, "corrected", "01 02 03", "30", null, true);
    Check(service.Preview(original.RawText, original.GroupName, MessageOrigin.Synthetic).Method == RecognitionMethod.HumanMemory);
    Check(service.Preview("01.02.03.各320", original.GroupName, MessageOrigin.Synthetic).Items.All(i => i.Amount == 320));
    Check(service.Preview(original.RawText, "DIFFERENT GROUP", MessageOrigin.Synthetic).Items.All(i => i.Amount == 310));
    Check(service.Preview(original.RawText, original.GroupName, MessageOrigin.ManualInput).Items.All(i => i.Amount == 310));
});
Test("No implicit learning unless user explicitly remembers", () =>
{
    var (store, service) = Fresh(); var original = Synthetic(service);
    service.Review(original.Id, ReviewStatus.Corrected, "corrected", "01", "30", null, false);
    Check(store.Memories().Count == 0);
});
Test("Return unclassifies and undo removes remembered mistake", () =>
{
    var (store, service) = Fresh(); var original = Synthetic(service);
    service.Review(original.Id, ReviewStatus.Returned, null, null, null, "SYNTHETIC return", true);
    Check(store.Stats().Unclassified == 1 && !service.Preview(original.RawText, original.GroupName, MessageOrigin.Synthetic).IsRecognized);
    var restored = service.UndoReview(original.Id);
    Check(restored.IsRecognized && store.Memories().Count == 0 && restored.Current.Items[0].Amount == 310);
});
Test("Re-review without remember invalidates own old memory", () =>
{
    var (store, service) = Fresh(); var original = Synthetic(service);
    service.Review(original.Id, ReviewStatus.Corrected, "corrected", "01", "30", null, true);
    service.Review(original.Id, ReviewStatus.Corrected, "corrected", "01", "40", null, false);
    Check(store.Memories().Count == 0);
});
Test("Historical reviewed messages cannot silently reclassify", () =>
{
    var (_, service) = Fresh(); var original = Synthetic(service);
    service.Review(original.Id, ReviewStatus.Confirmed, null, null, null, null, false);
    Throws(() => service.Reclassify(original.Id));
});
Test("Unclassified can be manually categorized and audited", () =>
{
    var (store, service) = Fresh(); var message = Synthetic(service, "SYNTHETIC unknown");
    var corrected = service.Review(message.Id, ReviewStatus.Corrected, "人工类别", null, null, null, true);
    Check(corrected.IsRecognized && corrected.Current.Items.Length == 0 && store.History(message.Id).Count == 1);
});
Test("Invalid correction never commits message or memory", () =>
{
    var (store, service) = Fresh(); var message = Synthetic(service);
    Throws(() => service.Review(message.Id, ReviewStatus.Corrected, "category", "01 02", "?", null, true));
    Check(store.Find(message.Id)!.ReviewStatus == ReviewStatus.Unreviewed && store.Memories().Count == 0 && store.History(message.Id).Count == 0);
});
Test("Optimistic review revision prevents stale overwrite", () =>
{
    var (store, service) = Fresh(); var message = Synthetic(service);
    service.Review(message.Id, ReviewStatus.Confirmed, null, null, null, null, false);
    Throws(() => store.CommitReview(message, message, "STALE SYNTHETIC", true));
    Check(store.History(message.Id).Count == 1);
});
Test("Search treats quotes percent and underscore literally", () =>
{
    var (store, service) = Fresh(); Synthetic(service, "SYNTHETIC 100%_' quoted", "SYNTHETIC 'group");
    Synthetic(service, "SYNTHETIC other");
    Check(store.Query(query: "%_'").Count == 1 && store.Query(group: "'group").Count == 1);
});
Test("Rules can persist pause edit delete and do not reseed on reopen", () =>
{
    var (store, _) = Fresh(); foreach (var rule in store.Rules()) store.DeleteRule(rule.Id);
    Check(new MessageStore(store.DatabasePath).Rules().Count == 0);
    store.SaveRule(new("test", "SYNTHETIC rule", "category", ["KEY"]));
    Check(store.Rules().Count == 1);
    store.SaveRule(store.Rules()[0] with { Enabled = false }); Check(!store.Rules()[0].Enabled);
    Throws(() => store.SaveRule(new("bad", "", "", [])));
});
Test("Adding rule reclassifies only explicitly requested unreviewed record", () =>
{
    var (store, service) = Fresh(); var message = Synthetic(service, "SYNTHETIC alpha");
    store.SaveRule(new("test", "alpha", "A", ["alpha"]));
    Check(!store.Find(message.Id)!.IsRecognized);
    Check(service.Reclassify(message.Id).Current.Category == "A");
});
Test("Database persists across reopen and online backup is readable", () =>
{
    var (store, service) = Fresh(); var message = Synthetic(service);
    var reopened = new MessageStore(store.DatabasePath); Check(reopened.Find(message.Id)!.Current.Items[0].Amount == 310);
    var backup = Path.Combine(scratchRoot, "backup-" + Guid.NewGuid().ToString("N") + ".db"); store.Backup(backup);
    Check(new MessageStore(backup).Stats().Total == 1); Throws(() => store.Backup(store.DatabasePath));
});
Test("Clear messages cascades history and memories but preserves rules", () =>
{
    var (store, service) = Fresh(); var message = Synthetic(service);
    service.Review(message.Id, ReviewStatus.Confirmed, null, null, null, null, true);
    int rules = store.Rules().Count; store.ClearMessages();
    Check(store.Stats().Total == 0 && store.Memories().Count == 0 && store.History(message.Id).Count == 0 && store.Rules().Count == rules);
});
Test("JSON roundtrip preserves per-item amounts and review source", () =>
{
    var (_, service) = Fresh(); var message = Synthetic(service);
    var json = JsonSerializer.Serialize(message, AssistantJson.Options);
    var copy = JsonSerializer.Deserialize<MessageRecord>(json, AssistantJson.Options)!;
    Check(copy.Origin == MessageOrigin.Synthetic && copy.Current.Items[0].Amount == 310 && copy.Current.Items[0].Number == "01");
});
Test("Hyphen list and 米 are explicit conventions, not numeric ranges", () =>
{
    var result = NumberAmountParser.Parse("01-03-05各20米");
    Check(result.Items.Select(i => i.Number).SequenceEqual(["01", "03", "05"]) && result.Items.All(i => i.Amount == 20));
    Check(result.SourceUnit == "米" && result.Evidence.Contains("解释为元"));
});
Test("Slash pair and 买 form require full input and preserve amounts", () =>
{
    Check(NumberAmountParser.Parse("04/10").Items.Single() == new NumberAmount("04", 10));
    Check(NumberAmountParser.Parse("05/20米").Items.Single().Amount == 20);
    Check(NumberAmountParser.Parse("06号买5元").Items.Single().Number == "06");
    Check(!NumberAmountParser.Parse("04/05/10").IsRecognized && !NumberAmountParser.Parse("50/20米").IsRecognized);
});
Test("Chinese amounts supported precisely and colloquial ambiguity rejected", () =>
{
    foreach (var pair in new[] { ("十",10m), ("二十",20m), ("十二",12m), ("一百零二",102m), ("三百一十",310m), ("两百",200m) })
        Check(NumberAmountParser.Parse("01各" + pair.Item1).Items.Single().Amount == pair.Item2);
    foreach (var raw in new[] { "一百二", "一二", "十零二", "二十十", "零" }) Check(!NumberAmountParser.Parse("01各" + raw).IsRecognized, raw);
});
Test("Known source labels are retained literally with trailing punctuation", () =>
{
    var result = NumberAmountParser.Parse("门特,01.02.各十,");
    Check(result.SourceLabel == "门特" && result.Items.Length == 2 && result.Items.All(i => i.Amount == 10));
    Check(NumberAmountParser.Parse("门，03.04各二十").SourceLabel == "门");
    Check(!NumberAmountParser.Parse("未知标签01.02各十").IsRecognized);
});
Test("Tail groups each carry their own amount and never expand into concrete numbers", () =>
{
    var result = NumberAmountParser.Parse("平特1-2尾各500");
    Check(result.Items.Length == 2 && result.Items.All(i => i.Kind == TargetKind.TailGroup && i.Amount == 500));
    Check(result.Items.Select(i => i.TargetDisplay).SequenceEqual(["1尾组", "2尾组"]) && result.SourceLabel == "平特");
    Check(NumberAmountParser.Parse("0-9尾各10").Items.Length == 2);
    Check(!NumberAmountParser.Parse("10尾各10").IsRecognized && !NumberAmountParser.Parse("1至3尾各10").IsRecognized);
});
Test("Confirmed trailing amount convention needs comma whitespace boundary", () =>
{
    var result = NumberAmountParser.Parse("01,02,03, 5");
    Check(result.Items.Length == 3 && result.Items.All(i => i.Amount == 5) && result.Warnings.Length > 0);
    Check(!NumberAmountParser.Parse("01,02,03").IsRecognized && !NumberAmountParser.Parse("01,02, 03").IsRecognized);
});
Test("Out-of-range concrete number rejects whole list and invalid legacy memory", () =>
{
    Check(!NumberAmountParser.Parse("01-50各10米").IsRecognized);
    var bad = new Recognition("old", RecognitionMethod.Manual, "SYNTHETIC legacy", [], [new("50", 10)], []);
    var memory = new HumanMemory(TextIdentity.Fingerprint("A", "SYNTHETIC old", MessageOrigin.Synthetic), bad, "SYNTHETIC");
    Check(!engine.Recognize("SYNTHETIC old", "A", MessageOrigin.Synthetic, [], [memory]).IsRecognized);
});
Test("Manual tail correction preserves type label original and history", () =>
{
    var (store, service) = Fresh(); var record = Synthetic(service, "平特1-2尾各500");
    var corrected = service.Review(record.Id, ReviewStatus.Corrected, "尾数组与单项金额", "1 2", "600", null, true, TargetKind.TailGroup);
    Check(corrected.Current.Items.All(i => i.Kind == TargetKind.TailGroup && i.Amount == 600) && corrected.Current.SourceLabel == record.Current.SourceLabel && corrected.ClassificationMarket == "澳门");
    Check(store.History(record.Id).Single().Before.Items.All(i => i.Amount == 500));
});
Test("Batch preview does not write; batch save preserves unknown lines and deduplicates", () =>
{
    var (store, service) = Fresh(); const string text = "01/10\r\n\r\nSYNTHETIC unknown\n02各十米\n01/10";
    var preview = service.PreviewLines(text, "A", MessageOrigin.Synthetic);
    Check(preview.Count == 4 && preview[1].Line == 3 && store.Stats().Total == 0);
    var saved = service.SubmitLines(text, "A", MessageOrigin.Synthetic);
    Check(saved.Count == 4 && saved.Count(r => r.Duplicate) == 1 && store.Stats().Total == 3 && store.Stats().Unclassified == 1);
});
Test("Batch source and size validation happens before writes", () =>
{
    var (store, service) = Fresh();
    Throws(() => service.SubmitLines("01/10\n02/20", "A", MessageOrigin.WindowsNotification));
    Throws(() => service.SubmitLines(string.Join('\n', Enumerable.Repeat("01/10", 201)), "A", MessageOrigin.Synthetic));
    Check(store.Stats().Total == 0);
});
Test("Batch insert is atomic on constraint failure", () =>
{
    var (store, service) = Fresh(); var existing = Synthetic(service);
    var a = existing with { Id = "SYNTHETIC collision", Fingerprint = "SYNTHETIC a" };
    var b = existing with { Id = "SYNTHETIC collision", Fingerprint = "SYNTHETIC b" };
    Throws(() => store.AddBatch([a,b]));
    Check(store.Stats().Total == 1 && store.Find("SYNTHETIC collision") is null);
});
Test("Old JSON records default to concrete number kind", () =>
{
    var item = JsonSerializer.Deserialize<NumberAmount>("{\"Number\":\"01\",\"Amount\":10}", AssistantJson.Options)!;
    Check(item.Kind == TargetKind.Number && item.Amount == 10);
});
Test("Startup command quotes an executable path containing spaces",()=>Check(StartupCommand.Build(@"C:\Synthetic Path\App.exe",false)=="\"C:\\Synthetic Path\\App.exe\""));
Test("Portable startup retains only the fixed portable argument",()=>Check(StartupCommand.Build(@"C:\Synthetic Path\App.exe",true)=="\"C:\\Synthetic Path\\App.exe\" --portable"));
Test("Startup command rejects relative paths and non executables",()=>{Throws(()=>StartupCommand.Build("app.exe",false));Throws(()=>StartupCommand.Build(@"C:\synthetic.txt",false));});
Test("Startup command rejects quotes and control characters",()=>{Throws(()=>StartupCommand.Build("C:\\bad\"name.exe",false));Throws(()=>StartupCommand.Build("C:\\bad\nname.exe",false));});
Test("Compact recognized display reports inclusion without faking human approval",()=>{
 var value=NumberAmountParser.Parse("07.19各20米");var message=new MessageRecord("display","display","测试群","07.19各20米",MessageOrigin.Synthetic,DateTimeOffset.Now,value,value);
 Check(message.CompactStatus=="已计入 40 元"&&message.ReviewStatus==ReviewStatus.Unreviewed&&!message.IsHumanReviewed);
 Check(message.CompactPreview==message.RawText&&!message.CompactStatus.Contains("待人工复核"));
 var json=JsonSerializer.Serialize(message,AssistantJson.Options);Check(!json.Contains("CompactPreview",StringComparison.OrdinalIgnoreCase)&&!json.Contains("CompactStatus",StringComparison.OrdinalIgnoreCase));
});
Test("Compact unknown and excluded states never claim counted amounts",()=>{
 var value=NumberAmountParser.Parse("测试普通消息");var message=new MessageRecord("display","display","测试群","测试普通消息",MessageOrigin.Synthetic,DateTimeOffset.Now,value,value);
 Check(message.CompactStatus=="未识别 · 未计入"&&(message with{ExcludedFromReports=true}).CompactStatus=="已排除"&&message.RawText=="测试普通消息");
});
Test("Ambiguous repeated numbers remain uncounted in compact display",()=>{
 var value=NumberAmountParser.Parse("03/10") with{Items=[new("03",10),new("03",10)]};var message=new MessageRecord("display","display","测试群","03.03各10",MessageOrigin.Synthetic,DateTimeOffset.Now,value,value);
 Check(message.CompactStatus=="需核对 · 未计入"&&!message.IsHumanReviewed);
});
Test("Compact group preview hides technical prefixes while original remains intact",()=>{
 var now=DateTimeOffset.Now;var value=NumberAmountParser.Parse("07.19各20米");var message=new MessageRecord("display","display","fixture@chatroom","wxid_synthetic:\n07.19各20米",MessageOrigin.Synthetic,now,value,value){NativeIdentity=new("fixture@chatroom","1",now,now,Guid.NewGuid(),1)};
 Check(message.CompactPreview=="07.19各20米"&&message.RawText.StartsWith("wxid_synthetic:")&&!message.CompactContext.Contains("fixture@chatroom"));
 var direct=message with{NativeIdentity=message.NativeIdentity with{Kind=ConversationKind.Direct}};Check(direct.CompactPreview.StartsWith("wxid_synthetic:"));
});
Console.WriteLine($"Manual-input prototype tests: {passed} passed, {failed} failed. Synthetic fixtures only; no Windows notifications.");
OverviewTests.Run(Test, Check, Throws, Fresh);
ZodiacTests.Run(Test, Check, Fresh);
HeaderMessageTests.Run(Test, Check, Fresh);
DefaultPlainTests.Run(Test, Check, Fresh);
PastedBetTests.Run(Test, Check, Fresh);
ParserComparisonTests.Run(Test, Check, Throws, Fresh);
ReconciliationTests.Run(Test, Check, Throws, Fresh);
NumberBoardTests.Run(Test, Check, Throws, Fresh);
Console.WriteLine($"All assistant tests: {passed} passed, {failed} failed. No WeChat integration test.");
return failed == 0 ? 0 : 1;
