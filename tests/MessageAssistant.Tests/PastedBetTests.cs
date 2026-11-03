using MessageAssistant.Core;
using MessageAssistant.Storage;
static class PastedBetTests
{
 public static void Run(Action<string,Action> test,Action<bool,string> check,Func<(MessageStore store,MessageService service)> fresh)
 {
  var cfg=ParserConfiguration.Default with{ZodiacTableVersion="2026-horse"};
  void C(bool value,string why="paste assertion"){check(value,why);}
  test("Current markets: default New Macau aliases Hong Kong and historical preservation",()=>{
   foreach(string prefix in new[]{"","新澳门","新澳","新奥","澳门","奥门","门"}){
    var result=PastedBetParser.Parse(prefix+"49/20",cfg);C(result.IsRecognized&&result.SourceLabel=="新澳门|特码",prefix+": "+result.SourceLabel);
   }
   C(PastedBetParser.Parse("香港平码07.19各20米",cfg).SourceLabel=="香港|平码");
   foreach(string raw in new[]{"香港新澳49/20","新澳香港49/20","港49/20"})C(!PastedBetParser.Parse(raw,cfg).IsRecognized,raw);
   var old=MessageClassification.Parse("澳门平码49/20",cfg);C(old.SourceLabel=="澳门|平码"&&MessageClassification.Market(old)=="澳门","Legacy recognition must retain its old market");
  });
  test("Current market configuration persists without recategorizing saved records",()=>{
   var legacy=System.Text.Json.JsonSerializer.Deserialize<ParserConfiguration>("{\"MacauAliases\":[\"澳门\",\"门\"],\"NewMacauAliases\":[\"新澳门\",\"新澳\"]}")!;legacy.Validate();
   C(PastedBetParser.Parse("门49/20",legacy).SourceLabel=="新澳门|特码"&&PastedBetParser.Parse("香港49/20",legacy).SourceLabel=="香港|特码");
   var (store,service)=fresh();service.Submit("49/20","旧记录",MessageOrigin.ManualInput);var before=System.Text.Json.JsonSerializer.Serialize(store.Query(limit:-1).Single());
   var config=store.ParsingConfiguration() with{HongKongAliases=["香港","香港彩"],PastedNewMacauAliases=["新澳门","澳门","新澳","新奥","奥门","门"]};store.SaveParsingConfiguration(config);
   var reopened=new MessageStore(store.DatabasePath);C(reopened.ParsingConfiguration().HongKongAliases.SequenceEqual(config.HongKongAliases));
   C(PastedBetParser.Parse("香港彩49/20",reopened.ParsingConfiguration()).SourceLabel=="香港|特码");
   C(System.Text.Json.JsonSerializer.Serialize(reopened.Query(limit:-1).Single())==before,"Configuration changed historical payload");
   bool rejected=false;try{(config with{HongKongAliases=["澳门"]}).Validate();}catch(ArgumentException){rejected=true;}C(rejected,"Ambiguous alias accepted");
   var record=store.Query(limit:-1).Single();var corrected=service.ReviewStructured(record.Id,record.Revision,"香港","特码",[new("49",20)],"人工改彩种");C(corrected.ClassificationMarket=="香港"&&System.Text.Json.JsonSerializer.Serialize(corrected.Automatic)==System.Text.Json.JsonSerializer.Serialize(record.Automatic)&&corrected.RawText==record.RawText);
  });
  test("Reset paste rules: separator and amount synonyms",()=>{
   foreach(string raw in new[]{"08。16。29个15","08/16/29各15","08—16—29各15","（08）（16）（29）个15","08｜16｜29各15","08。。、16 //29各15","０８。１６。２９个１５米","08=16=29各15"}){var r=PastedBetParser.Parse(raw,cfg);C(r.IsRecognized&&r.Items.Sum(x=>x.Amount)==45&&r.SourceLabel=="新澳门|特码",raw+": "+r.Evidence);}
   foreach(string raw in new[]{"08、16每个15元","08、16每号15","08、16各买15","各15元：08、16"})C(PastedBetParser.Parse(raw,cfg).Items.Sum(x=>x.Amount)==30,raw);
   foreach(string raw in new[]{"48/15","08号买15元","44=15米"})C(PastedBetParser.Parse(raw,cfg).Items.Sum(x=>x.Amount)==15,raw);
  });
  test("Reset paste rules: segments append and validate declared total",()=>{
   var r=PastedBetParser.Parse("8.16各120米，28.40个60米.4.14.24.34.44各5米，44=30米",cfg);C(r.IsRecognized&&r.Items.Sum(x=>x.Amount)==415,r.Evidence);C(r.Items.Where(x=>x.Number=="44").Sum(x=>x.Amount)==35);
   C(PastedBetParser.Parse("08、16各15，共30",cfg).Items.Sum(x=>x.Amount)==30);
   foreach(string raw in new[]{"08、16各15，共40","08、16共30","081629各15","08。50各15","08a16各15","08/16/29/15","08、16各15，取消16","08各10.5","08各一百八","08各10，未知内容","平码特码08各10","平特01各10"})C(!PastedBetParser.Parse(raw,cfg).IsRecognized,raw);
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
  test("Manual sessions persist empty names and rename without rewriting records",()=>{
   var (store,service)=fresh();var a=store.SaveManualSession(null,"自定义A");var b=store.SaveManualSession(null,"自定义A2");
   C(new MessageStore(store.DatabasePath).ManualSessions().Length==2,"Empty sessions must persist");
   service.CommitPaste(service.PreviewPaste("08各10","ignored",true,a.Id));service.CommitPaste(service.PreviewPaste("08各100","ignored",true,b.Id));
   var old=store.Query(group:a.Scope).Single();var before=System.Text.Json.JsonSerializer.Serialize(old);var pending=service.PreviewPaste("16各20","ignored",true,a.Id);
   var renamed=store.SaveManualSession(a.Id,"客户乙",a.Name);C(renamed.Id==a.Id);C(System.Text.Json.JsonSerializer.Serialize(store.Find(old.Id))==before,"Rename rewrote the record");
   bool rejected=false;try{service.CommitPaste(pending);}catch(InvalidOperationException){rejected=true;}C(rejected,"Stale renamed preview must fail");
   service.CommitPaste(service.PreviewPaste("16各20","",true,renamed.Id));store.SaveActiveManualSession(renamed.Id);
   var snapshot=store.GetOverviewWorkspace(new(null,"session",renamed.Scope));C(snapshot.Numbers.CombinedAmount==30&&snapshot.Statistics.Stats.Total==2&&snapshot.Statistics.Stats.Groups==1,"Session totals mixed");
   C(store.GetOverview(new(null,"session",renamed.Scope)).Stats.Total==2);
   C(service.PreviouslyPasted(service.PreviewPaste("08各10","",true,renamed.Id)),"Duplicate prompt lost after rename");
   C(store.GetAuditSnapshot(new(null,"session",renamed.Scope)).Records.Count==2);
   string backup=Path.Combine(Path.GetDirectoryName(store.DatabasePath)!,"session-backup.db");store.SaveAutoReceiveConfiguredGroups(false);store.Backup(backup);store.SaveManualSession(null,"之后新建");store.RestoreBackup(backup);
   C(store.ManualSessions().Length==2&&store.ActiveManualSession()==renamed.Id);C(store.GetOverviewWorkspace(new(null,"session",renamed.Scope)).Numbers.CombinedAmount==30);
  });
  test("Legacy manual groups become separate sessions without record mutation",()=>{
   var (store,service)=fresh();service.CommitPaste(service.PreviewPaste("08各10","旧群",true));service.CommitPaste(service.PreviewPaste("08各100","旧群2",true));
   var before=store.Query(limit:-1).Select(x=>System.Text.Json.JsonSerializer.Serialize(x)).ToArray();var sessions=store.ManualSessions();C(sessions.Length==2);var a=sessions.Single(x=>x.LegacyGroup=="旧群");
   C(store.Query(limit:-1).Select(x=>System.Text.Json.JsonSerializer.Serialize(x)).SequenceEqual(before));
   a=store.SaveManualSession(a.Id,"新会话名",a.Name);service.CommitPaste(service.PreviewPaste("16各20","",true,a.Id));C(store.GetOverviewWorkspace(new(null,"legacy session",a.Scope)).Numbers.CombinedAmount==30);
   C(store.GetOverviewWorkspace(new(null,"legacy session",a.Scope)).Statistics.Stats.Total==2);
   C(store.ManualSessions().Length==2,"Renamed sessions must not rediscover old names");
  });
  test("Explicit plain play and default special stay separate by session market and Excel",()=>{
   var (store,service)=fresh();var session=store.SaveManualSession(null,"玩法分开");
   foreach(string raw in new[]{"49/20","平码49/30","正码08各5","香港平码49/7","特码49/3","特49/2"})service.CommitPaste(service.PreviewPaste(raw,"",true,session.Id));
   foreach(string bad in new[]{"平码特码08各10","特码平码08各10","平码特兔80","平特08各10","49/20，平码49/30"})C(!PastedBetParser.Parse(bad,cfg).IsRecognized,bad);
   C(PastedBetParser.Parse("新澳门正码08各10",cfg).SourceLabel=="新澳门|平码");
   byte[] before=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(store.DatabasePath));
   var filter=new OverviewFilter(null,"分类",session.Scope,Market:"新澳门",Play:"平码");var board=store.GetOverviewWorkspace(filter).Numbers;C(board.CombinedAmount==35&&board.Numbers[48].Amount==30&&board.Numbers[7].Amount==5);
   C(store.GetOverviewWorkspace(filter with{Play="特码"}).Numbers.CombinedAmount==25);
   C(store.GetOverviewWorkspace(filter with{Market="香港"}).Numbers.CombinedAmount==7);
   C(store.GetOverviewWorkspace(filter with{Market="",Play=""}).Numbers.CombinedAmount==67);
   var audit=store.GetAuditSnapshot(filter);C(audit.Records.Count==2&&audit.Records.All(x=>x.ClassificationPlay=="平码"));
   using var zip=new System.IO.Compression.ZipArchive(new MemoryStream(AmountReportExport.Workbook(audit)));System.Xml.Linq.XNamespace n="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
   var details=System.Xml.Linq.XDocument.Load(zip.GetEntry("xl/worksheets/sheet5.xml")!.Open());C(details.Descendants(n+"t").Any(x=>x.Value=="平码")&&!details.Descendants(n+"t").Any(x=>x.Value=="特码"));
   var hk=store.GetAuditSnapshot(filter with{Market="香港"});C(hk.Records.Count==1&&hk.Records[0].Current.Items.Sum(x=>x.Amount)==7);
   using var hkZip=new System.IO.Compression.ZipArchive(new MemoryStream(AmountReportExport.Workbook(hk)));var hkDetails=System.Xml.Linq.XDocument.Load(hkZip.GetEntry("xl/worksheets/sheet5.xml")!.Open());C(hkDetails.Descendants(n+"t").Any(x=>x.Value=="香港")&&!hkDetails.Descendants(n+"t").Any(x=>x.Value=="新澳门"),"Hong Kong export mixed markets");
   C(before.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(store.DatabasePath))),"Filtering/export changed history");
  });
 }
}



