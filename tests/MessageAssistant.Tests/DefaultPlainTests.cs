using System.IO.Compression;
using System.Xml.Linq;
using MessageAssistant.Core;
using MessageAssistant.Storage;

internal static class DefaultPlainTests
{
 public static void Run(Action<string,Action> test,Action<bool,string> check,Func<(MessageStore Store,MessageService Service)> fresh)
 {
  void C(bool ok,string why="default plain assertion")=>check(ok,why);
  test("Unspecified numeric plays default to plain while explicit plays and tail objects remain distinct",()=>{
   foreach(var raw in new[]{"49/20","17 19各20米","澳门01各10","新奥02各30"}){var r=MessageClassification.Parse(raw,ParserConfiguration.Default);C(r.IsRecognized&&MessageClassification.Play(r)=="平码",raw);}
   foreach(var (raw,play) in new[]{("澳门特码01各10","特码"),("特01.02各20","特码"),("特49/5","特码"),("平特01各10","平特"),("平特1-2尾各500","尾组")})C(MessageClassification.Play(MessageClassification.Parse(raw,ParserConfiguration.Default))==play,raw);
   foreach(var raw in new[]{"特肖牛各10","中特17各20"})C(!MessageClassification.Parse(raw,ParserConfiguration.Default).IsRecognized,"Cannot globally strip 特 from unsupported words");
   C(MessageClassification.Play(Recognition.Unknown("合成未知"))=="未注明");
   var invalid=new Recognition("合成无效",RecognitionMethod.Manual,"",[],[new("50",10)],[],"澳门|未注明");C(MessageClassification.Play(invalid)=="未注明");
   C(MessageClassification.Play(invalid with{Items=[new("01",10)],SourceLabel="待确认|未注明"})=="未注明");
  });
  test("Existing unspecified records filter to Macau plain and exports agree without changing stored bytes",()=>{
   var (store,service)=fresh();var now=DateTimeOffset.Now;
   foreach(var (id,text) in new[]{("old-plain-one","49/20"),("old-plain-two","17 19各20米")}){
    var r=NumberAmountParser.Parse(text) with{SourceLabel="澳门|未注明"};store.Add(new(id,id,"合成默认平码",text,MessageOrigin.ManualInput,now,r,r));
   }
   service.Submit("澳门特码03各5","合成默认平码",MessageOrigin.ManualInput);
   service.Submit("新澳门平码04各7","合成默认平码",MessageOrigin.ManualInput);
   var reopened=new MessageStore(store.DatabasePath);var before=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(store.DatabasePath));var filter=new OverviewFilter(null,"默认平码",Market:"澳门",Play:"平码");
   var board=reopened.GetOverviewWorkspace(filter).Numbers;C(board.NumberAmount==60&&board.IncludedMessages==2&&board.Numbers[16].Amount==20&&board.Numbers[18].Amount==20&&board.Numbers[48].Amount==20);
   C(reopened.GetOverviewWorkspace(filter with{Play="特码"}).Numbers.NumberAmount==5);
   C(reopened.GetOverviewWorkspace(filter with{Market="新澳门"}).Numbers.NumberAmount==7);
   C(reopened.GetOverviewWorkspace(filter with{Play="平特"}).Numbers.CombinedAmount==0);
   var snapshot=reopened.GetAuditSnapshot(filter);C(snapshot.Records.Count==2&&snapshot.Records.All(x=>x.ClassificationPlay=="平码"));
   using var zip=new ZipArchive(new MemoryStream(AmountReportExport.Workbook(snapshot)));XNamespace n="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
   var details=XDocument.Load(zip.GetEntry("xl/worksheets/sheet5.xml")!.Open());C(details.Descendants(n+"t").Count(x=>x.Value=="平码")==3,"Every detailed item exports the projected play");
   var old=reopened.Find("old-plain-one")!;C(old.Automatic.SourceLabel=="澳门|未注明"&&old.Current.SourceLabel=="澳门|未注明"&&old.Revision==0&&reopened.History(old.Id).Count==0);
   C(before.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(store.DatabasePath))),"Filtering and export must preserve original database pages");
  });
 }
}
