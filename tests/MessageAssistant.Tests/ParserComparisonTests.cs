using System.Text.Json;
using MessageAssistant.Core;
using MessageAssistant.Storage;

internal static class ParserComparisonTests
{
 public static void Run(Action<string,Action> test,Action<bool,string> check,Action<Action> reject,Func<(MessageStore Store,MessageService Service)> fresh)
 {
  void C(bool value,string why="parser comparison assertion")=>check(value,why);
  test("Draft parser impact is read only including settings revisions receipts and alerts",()=>{
   var (store,service)=fresh();var one=service.Submit("07/40","合成规则",MessageOrigin.Synthetic).Message;
   service.Submit("03各10米","合成规则",MessageOrigin.Synthetic);
   var before=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(store.DatabasePath));
   var saved=store.ParsingConfiguration();var report=store.CompareParsingConfiguration(saved with{Slash=false});
   C(report.Rows.Count==2&&report.Changed==1&&report.Current.CombinedAmount==50&&report.Trial.CombinedAmount==10);
   C(store.Find(one.Id)!.Revision==0&&store.History(one.Id).Count==0&&store.Memories().Count==0&&store.Alerts().Count==0&&store.ParsingConfiguration().Slash);
   C(report.Rows.Single(x=>x.Stored.Id==one.Id).RuleChanged);
   C(store.GetAuditSnapshot(new(null,"全部",IncludeSynthetic:true)).Records.All(x=>x.Revision==0));
   C(JsonSerializer.Serialize(store.Find(one.Id)!.Current,AssistantJson.Options)==JsonSerializer.Serialize(one.Current,AssistantJson.Options));
   C(before.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(store.DatabasePath))),"Comparison must not change any database page");
  });
  test("Trial totals preserve confirmed corrected returned and excluded records",()=>{
   var (store,service)=fresh();var rows=new[]{"01/10","02/20","03/30","04/40","05/50"}.Select(x=>service.Submit(x,"合成保护",MessageOrigin.Synthetic).Message).ToArray();
   service.Review(rows[0].Id,ReviewStatus.Confirmed,null,null,null,null,false);
   service.Review(rows[1].Id,ReviewStatus.Corrected,"号码","02","25",null,false);
   service.Review(rows[2].Id,ReviewStatus.Returned,null,null,null,null,false);
   store.SetReportDisposition(rows[3].Id,0,true,"合成排除");
   var report=store.CompareParsingConfiguration(ParserConfiguration.Default with{Slash=false});
   C(report.Protected==4&&report.Current.CombinedAmount==85&&report.Trial.CombinedAmount==35);
   C(report.Current.IncludedMessages==3&&report.Trial.IncludedMessages==2);
   C(report.Rows.Single(x=>x.Stored.Id==rows[2].Id).Protected&&!store.Find(rows[2].Id)!.Current.IsRecognized);
  });
  test("Rule deltas distinguish saved configuration from historical stored results",()=>{
   var (store,service)=fresh();service.Submit("49/20","合成旧结果",MessageOrigin.Synthetic);
   store.SaveParsingConfiguration(ParserConfiguration.Default with{Slash=false});
   var report=store.CompareParsingConfiguration(store.ParsingConfiguration());
   C(report.Changed==0&&report.StoredDifferences==1&&report.Current.CombinedAmount==20&&report.Trial.CombinedAmount==0);
  });
  test("Comparison uses group source text and private raw text plus scoped human memory",()=>{
   var now=DateTimeOffset.Now;var config=ParserConfiguration.Default;
   var result=MessageClassification.Parse("49/20",config);
   var group=new MessageRecord("g","g","同名群","wxid_synthetic:\n49/20",MessageOrigin.WeChatGroup,now,result,result){NativeIdentity=new("synthetic-room@chatroom","1",now,now,Guid.NewGuid(),1)};
   var direct=group with{Id="d",Origin=MessageOrigin.WeChatPrivate,NativeIdentity=group.NativeIdentity! with{RoomId="wxid_synthetic_contact",Kind=ConversationKind.Direct}};
   var memory=new HumanMemory(TextIdentity.Fingerprint(group.NativeIdentity!.RoomId,group.RecognitionText,group.Origin),result,"source");
   var report=ParserComparison.Compare([group,direct],2,config,config with{Slash=false},[],[memory],now);
   C(report.Rows[0].DraftRules.Method==RecognitionMethod.HumanMemory&&report.Rows[0].DraftRules.Items.Sum(x=>x.Amount)==20);
   C(!report.Rows[1].DraftRules.IsRecognized&&report.Rows[1].Stored.RecognitionText.StartsWith("wxid_synthetic:"));
  });
  test("Bounded latest sample reports truncation and cancellation without modifying the store",()=>{
   var (store,service)=fresh();for(int i=0;i<1003;i++)service.Submit("49/20","合成样本"+i,MessageOrigin.Synthetic);
   var report=store.CompareParsingConfiguration(ParserConfiguration.Default with{Slash=false});
   C(report.Available==1003&&report.Rows.Count==1000&&report.Truncated&&report.Current.CombinedAmount==20000&&report.Trial.CombinedAmount==0);
   using var canceled=new CancellationTokenSource();canceled.Cancel();bool wasCanceled=false;try{store.CompareParsingConfiguration(ParserConfiguration.Default,canceled.Token);}catch(OperationCanceledException){wasCanceled=true;}C(wasCanceled);
   reject(()=>store.CompareParsingConfiguration(ParserConfiguration.Default with{MacauAliases=[]}));C(store.Stats().Total==1003&&store.ParsingConfiguration().Slash);
   var (empty,_)=fresh();C(empty.CompareParsingConfiguration(ParserConfiguration.Default).Rows.Count==0);
  });
  test("Meaning comparison ignores evidence and order but preserves repeated targets table and market",()=>{
   var a=MessageClassification.Parse("01.02各10",ParserConfiguration.Default);
   C(ParserComparison.SameOutcome(a,a with{Evidence="其他说明",Warnings=["说明"],Items=a.Items.Reverse().ToArray()}));
   C(!ParserComparison.SameOutcome(a,a with{Items=[new("01",20),new("02",0)]}));
   C(!ParserComparison.SameOutcome(a,a with{Items=[new("01",5),new("01",5),new("02",10)]}));
   C(!ParserComparison.SameOutcome(a,a with{SourceLabel="新澳门|未注明"}));
   C(!ParserComparison.SameOutcome(a,a with{ZodiacTableVersion="2026-horse"}));
  });
 }
}
