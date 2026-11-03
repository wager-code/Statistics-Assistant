using MessageAssistant.Core;
using MessageAssistant.Storage;
static class PastedBetTests
{
 public static void Run(Action<string,Action> test,Action<bool,string> check,Func<(MessageStore store,MessageService service)> fresh)
 {
  var cfg=ParserConfiguration.Default with{ZodiacTableVersion="2026-horse"};
  void C(bool value,string why="paste assertion"){check(value,why);}
  test("Reset paste rules: separator and amount synonyms",()=>{
   foreach(string raw in new[]{"08。16。29个15","08/16/29各15","08—16—29各15","（08）（16）（29）个15","08｜16｜29各15","08。。、16 //29各15","０８。１６。２９个１５米","08=16=29各15"}){var r=PastedBetParser.Parse(raw,cfg);C(r.IsRecognized&&r.Items.Sum(x=>x.Amount)==45&&r.SourceLabel=="澳门|特码",raw+": "+r.Evidence);}
   foreach(string raw in new[]{"08、16每个15元","08、16每号15","08、16各买15","各15元：08、16"})C(PastedBetParser.Parse(raw,cfg).Items.Sum(x=>x.Amount)==30,raw);
   foreach(string raw in new[]{"48/15","08号买15元","44=15米"})C(PastedBetParser.Parse(raw,cfg).Items.Sum(x=>x.Amount)==15,raw);
  });
  test("Reset paste rules: segments append and validate declared total",()=>{
   var r=PastedBetParser.Parse("8.16各120米，28.40个60米.4.14.24.34.44各5米，44=30米",cfg);C(r.IsRecognized&&r.Items.Sum(x=>x.Amount)==415,r.Evidence);C(r.Items.Where(x=>x.Number=="44").Sum(x=>x.Amount)==35);
   C(PastedBetParser.Parse("08、16各15，共30",cfg).Items.Sum(x=>x.Amount)==30);
   foreach(string raw in new[]{"08、16各15，共40","08、16共30","081629各15","08。50各15","08a16各15","08/16/29/15","08、16各15，取消16","08各10.5","08各一百八","08各10，未知内容","平码08各10","平特01各10"})C(!PastedBetParser.Parse(raw,cfg).IsRecognized,raw);
  });
  test("Reset paste rules: zodiac allocation and distinct market",()=>{
   var r=PastedBetParser.Parse("新澳特兔80",cfg);C(r.IsRecognized&&r.SourceLabel=="新澳门|特码"&&r.Items.Length==4&&r.Items.All(x=>x.Amount==20),r.Evidence);
   C(PastedBetParser.Parse("虎兔各数8",cfg).Items.Sum(x=>x.Amount)==64);
   C(PastedBetParser.Parse("特马1",cfg).Items.All(x=>x.Amount==0.2m));
   C(!PastedBetParser.Parse("特兔80",ParserConfiguration.Default).IsRecognized);
   C(!PastedBetParser.Parse("虎兔羊三连30",cfg).IsRecognized);
  });
  test("Pasted batches: idempotence intentional repeat exact groups and persistence",()=>{
   var (store,service)=fresh();
   var draft=service.PreviewPaste("08各10\n08各10\n44各5米，44=30米\n未知", "A",true);C(store.Stats().Total==0);
   service.CommitPaste(draft);service.CommitPaste(draft);C(store.Stats().Total==4);
   C(service.PreviouslyPasted(service.PreviewPaste("08各10","A",true)));
   service.CommitPaste(service.PreviewPaste("08各10","A",true));
   service.CommitPaste(service.PreviewPaste("08各100","A2",true));
   var snapshot=store.GetOverviewWorkspace(new(null,"A",ConversationFilter.ExactName("A")));C(snapshot.Numbers.CombinedAmount==65&&snapshot.Statistics.Stats.Total==5);
   var audit=store.GetAuditSnapshot(new(null,"A",ConversationFilter.ExactName("A")));C(audit.Records.Count==5&&audit.Records.All(x=>x.GroupName=="A"));
   var xlsx=AmountReportExport.Workbook(audit);using var zip=new System.IO.Compression.ZipArchive(new MemoryStream(xlsx));C(zip.Entries.Any(x=>x.FullName=="xl/workbook.xml"));
   var reopened=new MessageStore(store.DatabasePath);C(reopened.GetOverviewWorkspace(new(null,"A",ConversationFilter.ExactName("A"))).Numbers.CombinedAmount==65);
  });
 }
}
