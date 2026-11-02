using MessageAssistant.Core;
using MessageAssistant.Storage;

internal static class ZodiacTests
{
 public static void Run(Action<string,Action> test,Action<bool,string> check,Func<(MessageStore Store,MessageService Service)> fresh)
 {
  var config=ParserConfiguration.Default with{ZodiacTableVersion="2026-horse"};
  void C(bool value,string why="zodiac assertion")=>check(value,why);
  test("Confirmed prefixes distinguish plain numbers from special numbers",()=>{
   foreach(var (raw,market,play) in new[]{("门,05.17.29.41各三十","澳门","平码"),("门特05.17.29.41各三十","澳门","特码"),("新澳,05.17.29.41各三十","新澳门","平码"),("新澳特05.17.29.41各三十","新澳门","特码")}){var r=MessageClassification.Parse(raw,config);C(r.IsRecognized&&MessageClassification.Market(r)==market&&MessageClassification.Play(r)==play&&r.Items.Sum(x=>x.Amount)==120,raw);}
   C(MessageClassification.Play(MessageClassification.Parse("澳门01各10",config))=="未注明");
  });
  test("Zodiac per-number expansion uses an explicitly selected complete 49-number table",()=>{
   var result=MessageClassification.Parse("新澳特牛龙狗各数10",config);
   C(result.IsRecognized&&result.Items.Length==12&&result.Items.Sum(x=>x.Amount)==120&&MessageClassification.Market(result)=="新澳门"&&MessageClassification.Play(result)=="特码");
   C(result.Items.Select(x=>x.Number).ToHashSet().SetEquals(new[]{"06","18","30","42","03","15","27","39","09","21","33","45"}));
   var all=MessageClassification.Parse("特码鼠牛虎兔龙蛇马羊猴鸡狗猪各1一个数",config);C(all.Items.Length==49&&all.Items.Select(x=>x.Number).Distinct().Count()==49&&all.Items.Sum(x=>x.Amount)==49);
   C(MessageClassification.Parse("马各数2.50米",config).Items.Sum(x=>x.Amount)==12.5m);
   C(MessageClassification.Parse("羊各三十一个数",config).Items.Sum(x=>x.Amount)==120);
  });
  test("Ambiguous zodiac objects, invalid amounts and missing historical tables never become numbers",()=>{
   foreach(string raw in new[]{"牛龙狗各10","猪平特300","牛猪鼠三连30","牛牛各数10","牛各数0","牛各数1.001","牛各数10元一共20","牛各数10一个数"})C(!MessageClassification.Parse(raw,config).IsRecognized,raw);
   C(!MessageClassification.Parse("牛各数10",ParserConfiguration.Default).IsRecognized);
   C(!MessageClassification.Parse("牛各数10米",config with{Mi=false}).IsRecognized);
   C(!MessageClassification.Parse("牛各数10",config with{Each=false}).IsRecognized);
   C(!MessageClassification.Parse("新澳特牛各数10；澳门特码龙各数20",config).IsRecognized);
  });
  test("Expanded number records retain the table version across local storage and exports",()=>{
   var (store,service)=fresh();store.SaveParsingConfiguration(config);
   var row=service.Submit("新澳特牛龙狗各数10","合成展开",MessageOrigin.ManualInput).Message;
   var reopened=new MessageStore(store.DatabasePath);C(reopened.Find(row.Id)!.Current.ZodiacTableVersion=="2026-horse");
   var filter=new OverviewFilter(null,"生肖展开",Market:"新澳门",Play:"特码");C(reopened.GetOverviewWorkspace(filter).Numbers.NumberAmount==120);
   C(AmountReportExport.Workbook(reopened.GetAuditSnapshot(filter)).Length>1000);
   reopened.SaveParsingConfiguration(ParserConfiguration.Default);C(reopened.Find(row.Id)!.Current.Items.Length==12&&reopened.Find(row.Id)!.Revision==0);
  });
 }
}
