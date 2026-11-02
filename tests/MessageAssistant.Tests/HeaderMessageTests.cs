using System.Text.Json;
using System.IO.Compression;
using System.Xml.Linq;
using MessageAssistant.Core;
using MessageAssistant.Storage;

internal static class HeaderMessageTests
{
 public const string TeachingExample="澳门特码，牛虎鼠各3一个数，羊各6一个数，01.02.各4米，12各9米，01.02.03.12.各2米";
 public static void Run(Action<string,Action> test,Action<bool,string> check,Func<(MessageStore Store,MessageService Service)> fresh)
 {
  void C(bool ok,string why="header message assertion")=>check(ok,why);
  var configuration=ParserConfiguration.Default with{ZodiacTableVersion="2026-horse"};
  test("Confirmed 85-yuan teaching message preserves all 23 entries and 19 distinct numbers",()=>{
   var result=MessageClassification.Parse(TeachingExample,configuration);
   C(result.IsRecognized&&result.Items.Length==23&&result.Items.Select(x=>x.Number).Distinct().Count()==19&&result.Items.Sum(x=>x.Amount)==85,"Full teaching example");
   var totals=result.Items.GroupBy(x=>int.Parse(x.Number)).ToDictionary(x=>x.Key,x=>x.Sum(i=>i.Amount));
   C(totals[12]==17&&totals[1]==6&&totals[2]==6&&totals[3]==2&&totals[24]==6);
   C(result.SourceLabel=="澳门|特码"&&result.ZodiacTableVersion=="2026-horse"&&result.Warnings.Any(x=>x.Contains("重复")));
  });
  test("Standalone headers scope complete clauses while punctuation inside lists and decimal amounts stays intact",()=>{
   foreach(var (raw,market,play,total) in new[]{("门，01,02各2.50米；03/4.25","澳门","平码",9.25m),("新澳正码：牛各数10，01各20","新澳门","平码",60m),("特码\n01.02各\n10\n03号买5元","澳门","特码",25m),("澳门特码，01,02,03, 5","澳门","特码",15m),("门特，01各10，02各20，","澳门","特码",30m)}){
    var result=MessageClassification.Parse(raw,configuration);C(result.IsRecognized&&MessageClassification.Market(result)==market&&MessageClassification.Play(result)==play&&result.Items.Sum(x=>x.Amount)==total,raw);
   }
   var list=MessageClassification.Parse("门，03,04,05,07,09,15,21,29,30,32,33,34,37,41,42,45,46,48, 5",configuration);C(list.Items.Length==18&&list.Items.Sum(x=>x.Amount)==90);
  });
  test("A bad or conflicting clause and ambiguous comma meanings never partially contribute",()=>{
   foreach(string raw in new[]{"澳门特码，01各10，02各","澳门特码，01各10，50各20","澳门特码，01各10，牛各10","澳门特码，01各10，新澳特02各20","澳门特码，01各10，平码02各20","澳门特码，01,02, 5,03各10","澳门特码，牛各数10，01各1.001","澳门特码，01各10，测试普通消息","澳门特码，01各10，1-2尾各500"}){
    var result=MessageClassification.Parse(raw,configuration);C(!result.IsRecognized&&result.Items.Length==0,raw);
   }
   C(!MessageClassification.Parse(TeachingExample,ParserConfiguration.Default).IsRecognized,"Missing zodiac table cannot admit numeric subset");
   C(!MessageClassification.Parse("澳门特码，01各10，02/20",configuration with{Slash=false}).IsRecognized);
   C(!MessageClassification.Parse("澳门特码，01各10，02各20米",configuration with{Mi=false}).IsRecognized);
   C(!MessageClassification.Parse("澳门特码，01各10，牛各数20",configuration with{Each=false}).IsRecognized);
  });
  test("Header context does not cross messages or silently govern an ordinary first clause",()=>{
   var first=MessageClassification.Parse("新澳特，01各10，02各20",configuration);var next=MessageClassification.Parse("03各30",configuration);
   C(first.SourceLabel=="新澳门|特码"&&next.SourceLabel=="澳门|未注明");
   C(!MessageClassification.Parse("新澳特码01各10；02各20",configuration).IsRecognized);
   C(!MessageClassification.Parse("新澳特码01各10，02各20",configuration).IsRecognized);
   C(MessageClassification.Parse("澳门特码，01各10",configuration).Category=="号码与单项金额");
  });
  test("Header complexity is bounded and 101 real clauses fail closed",()=>{
   C(!MessageClassification.Parse("澳门特码，"+string.Join(',',Enumerable.Repeat("01各10",101)),configuration).IsRecognized);
   C(!MessageClassification.Parse("澳门特码，"+string.Join(',',Enumerable.Repeat("01",600))+"各10",configuration).IsRecognized);
   C(!MessageClassification.Parse("澳门特码，",configuration).IsRecognized);
  });
  test("Teaching message reaches storage review export and frozen reconciliation without losing raw text",()=>{
   var (store,service)=fresh();store.SaveParsingConfiguration(configuration);
   var row=service.Submit(TeachingExample,"合成多段",MessageOrigin.Synthetic).Message;
   var filter=new OverviewFilter(null,"合成完整分段",IncludeSynthetic:true,Market:"澳门",Play:"特码");
   C(store.GetOverviewWorkspace(filter).Numbers.CombinedAmount==0&&NumberBoardPolicy.ExclusionReason(row)!.Contains("重复"));
   var before=store.SaveReconciliation(filter).Snapshot;
   var confirmed=service.Review(row.Id,ReviewStatus.Confirmed,null,null,null,"合成核对完整追加",false,expectedRevision:0);
   var board=store.GetOverviewWorkspace(filter).Numbers;
   C(board.CombinedAmount==85&&board.Numbers[11].Amount==17&&board.Numbers[0].Amount==6&&board.IncludedMessages==1);
   C(confirmed.RawText==TeachingExample&&confirmed.Automatic.Items.Length==23&&confirmed.Revision==1&&store.History(row.Id).Count==1);
   C(store.SaveReconciliation(filter).Snapshot.Amount==85&&before.Amount==0&&!store.ReconciliationMatchesCurrent(before));
   var reopened=new MessageStore(store.DatabasePath);C(reopened.Find(row.Id)!.Current.ZodiacTableVersion=="2026-horse");
   var bytes=AmountReportExport.Workbook(reopened.GetAuditSnapshot(filter));using var zip=new ZipArchive(new MemoryStream(bytes));
   var xml=XDocument.Load(zip.GetEntry("xl/worksheets/sheet5.xml")!.Open());XNamespace n="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
   var details=xml.Descendants(n+"row").Skip(1).ToArray();C(details.Length==23,"Every original item must be exported");
   C(details.Sum(r=>decimal.Parse(r.Elements(n+"c").Single(c=>(string?)c.Attribute("r")=="I"+(string?)r.Attribute("r")).Element(n+"v")!.Value,System.Globalization.CultureInfo.InvariantCulture))==85);
   C(JsonSerializer.Serialize(reopened.Find(row.Id)!.Automatic,AssistantJson.Options)==JsonSerializer.Serialize(row.Automatic,AssistantJson.Options));
   service.UndoReview(row.Id,1);C(store.GetOverviewWorkspace(filter).Numbers.CombinedAmount==0&&store.Reconciliations().Any(x=>x.Amount==85));
  });
 }
}
