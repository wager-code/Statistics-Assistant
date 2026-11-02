using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using MessageAssistant.Core;
using MessageAssistant.Storage;
using Microsoft.Data.Sqlite;

int checks=0;void Check(bool ok,string why){if(!ok)throw new Exception("FAIL "+why);checks++;}
void Reject(Action action,string why){try{action();}catch(Exception ex)when(ex is InvalidOperationException or InvalidDataException or ArgumentException or OperationCanceledException){checks++;return;}throw new Exception("FAIL "+why);}
string root=Path.Combine(Path.GetTempPath(),"RecordAuditTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
var all=new OverviewFilter(null,"合成全量",IncludeSynthetic:true);
try
{
 var path=Path.Combine(root,"messages.db");var store=new MessageStore(path);var service=new MessageService(store);
 var known=service.Submit("会议通知：SYNTHETIC","组甲",MessageOrigin.Synthetic).Message;
 var unknown=service.Submit("SYNTHETIC未知文本","组甲",MessageOrigin.Synthetic).Message;
 Check(known.AuditState==RecordAuditState.Pending&&unknown.AuditState==RecordAuditState.Pending,"recognition is not human review");
 Check(known.SourceEvidence.SenderCandidate is null&&!known.SourceEvidence.SenderVerified,"manual source identity unknown");
 var first=store.GetAuditSnapshot(all);Check(first.Counts==new AuditCounts(2,2,0,0),"complete initial status counts");
 var reviewed=service.Review(known.Id,ReviewStatus.Confirmed,null,null,null,"合成确认",true,expectedRevision:0);
 Check(reviewed.AuditState==RecordAuditState.Reviewed&&reviewed.Revision==1,"review state changes");
 var review=store.History(known.Id).Single();Check(review.BeforeRevision==0&&review.AfterRevision==1&&review.BeforeReview==ReviewStatus.Unreviewed&&review.AfterReview==ReviewStatus.Confirmed,"review event preserves states and revision");
 Reject(()=>service.Review(known.Id,ReviewStatus.Confirmed,null,null,null,null,false,expectedRevision:0),"stale confirm rejected");
 Reject(()=>service.UndoReview(known.Id,0),"stale undo rejected");Reject(()=>service.Reclassify(known.Id,0),"stale reclassify rejected");
 Reject(()=>store.SetReportDisposition(known.Id,1,true," "),"exclusion reason required");
 Reject(()=>store.SetReportDisposition(known.Id,1,true,new string('甲',1001)),"reason length bounded");
 Reject(()=>store.SetReportDisposition(known.Id,0,true,"过期"),"stale exclusion rejected");
 var excluded=store.SetReportDisposition(known.Id,1,true,"合成排除原因");
 Check(excluded.AuditState==RecordAuditState.Excluded&&excluded.RawText==known.RawText&&JsonSerializer.Serialize(excluded.Automatic,AssistantJson.Options)==JsonSerializer.Serialize(reviewed.Automatic,AssistantJson.Options)&&JsonSerializer.Serialize(excluded.Current,AssistantJson.Options)==JsonSerializer.Serialize(reviewed.Current,AssistantJson.Options),"exclusion preserves original and recognition");
 Check(store.Stats().Total==2&&store.Memories().Count==0,"excluded memory not applied and raw still present");
 Reject(()=>service.UndoReview(known.Id,excluded.Revision),"excluded review cannot be silently changed");
 Reject(()=>store.SetReportDisposition(known.Id,excluded.Revision,true,"重复"),"duplicate disposition rejected");
 var frozen=store.GetAuditSnapshot(all);Check(frozen.Counts==new AuditCounts(2,1,0,1)&&frozen.History[known.Id].Count==2,"snapshot includes audit history");
 var restored=store.SetReportDisposition(known.Id,excluded.Revision,false,"合成恢复原因");
 Reject(()=>store.CommitReview(restored,restored with{RawText="改写原文"},"合成尝试",false),"review cannot replace original raw text");
 Reject(()=>store.CommitReview(restored,restored with{ExcludedFromReports=true},"合成尝试",false),"review cannot bypass disposition audit");
 Reject(()=>store.Add(restored with{Id="bad-exclusion",Fingerprint="bad-exclusion",ExcludedFromReports=true}),"generic insert cannot inject excluded state");
 Check(restored.AuditState==RecordAuditState.Reviewed&&store.Memories().Count==1,"restore keeps prior human review and experience");
 Check(frozen.Records.Single(x=>x.Id==known.Id).ExcludedFromReports&&frozen.History[known.Id].Count==2,"frozen snapshot unchanged by later writes");
 var returning=service.Review(unknown.Id,ReviewStatus.Corrected,"记录分类",null,null,null,false,expectedRevision:0);
 returning=service.Review(unknown.Id,ReviewStatus.Returned,null,null,null,null,false,expectedRevision:returning.Revision);
 Check(returning.AuditState==RecordAuditState.Pending,"returned record is pending");
 var snapshot=store.GetAuditSnapshot(all);Check(snapshot.Counts.Total==snapshot.Counts.Pending+snapshot.Counts.Reviewed+snapshot.Counts.Excluded,"status partition accounts for every record");
 Check(store.GetAuditSnapshot(all,AuditSelection.Reviewed).Records.Single().Id==known.Id,"reviewed filter");Check(store.GetAuditSnapshot(all,AuditSelection.Pending).Records.Single().Id==unknown.Id,"pending filter");
 Check(store.GetAuditSnapshot(all with{Group="不存在"}).Counts.Total==0,"group filter");Check(store.GetAuditSnapshot(all with{Query="未知"}).Records.Single().Id==unknown.Id,"text filter");Check(store.GetAuditSnapshot(all with{IncludeSynthetic=false}).Counts.Total==0,"synthetic isolation");
 using(var cancel=new CancellationTokenSource()){cancel.Cancel();Reject(()=>store.GetAuditSnapshot(all,cancellationToken:cancel.Token),"cancelled snapshot not published");}
 var target=store.SaveMonitor(new(ConversationKind.Group,"fixture@chatroom","合成来源群",MonitorPreference.Enabled),null);var now=DateTimeOffset.UtcNow;var session=Guid.NewGuid();
 var native=service.SubmitNative(new(session,target.TargetId,1,123,(uint)now.ToUnixTimeSeconds(),0x7bff,"wxid_synthetic:\n会议通知",now),new(session,target.TargetId,1,now.ToUnixTimeSeconds()-1)).Message!;
 Check(native.SourceEvidence.RoomId==target.TargetId&&native.SourceEvidence.NativeMessageId=="123"&&native.SourceEvidence.SenderCandidate=="wxid_synthetic"&&!native.SourceEvidence.SenderVerified,"native text prefix stays unverified");
 Check((native with{Origin=MessageOrigin.ImportedText}).SourceEvidence.RoomId is null,"import cannot claim native identity");
 Check((native with{RawText="昵称:\n会议通知"}).SourceEvidence.SenderCandidate is null,"non-identifier text not guessed");
 Check(store.GetOverviewWorkspace(all).Statistics.Sources.Any(x=>x.Label=="微信监控"),"native source not mislabeled as Windows notification");
 Check(store.GetAuditSnapshot(all with{Window=new(now.AddDays(1),now.AddDays(2))}).Counts.Total==0,"date scope excludes outside records");
 var nullCategory=unknown with{ReviewStatus=ReviewStatus.Confirmed};Check(nullCategory.AuditState==RecordAuditState.Pending,"invalid confirmed unknown is not shown as human verified");
 var boardRecord=service.Submit("01/1","普通合成字段",MessageOrigin.Synthetic).Message;store.SetReportDisposition(boardRecord.Id,0,true,"合成排除");Check(store.GetOverviewWorkspace(all).Numbers.NumberAmount==0,"excluded valid numeric fields do not contribute");
 var exportSnapshot=store.GetAuditSnapshot(all);
 byte[] workbook=RecordAuditExport.Workbook(exportSnapshot);using(var zip=new ZipArchive(new MemoryStream(workbook)))
 {
  XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
  foreach(var part in zip.Entries)using(var stream=part.Open())XDocument.Load(stream);
  using var source=zip.GetEntry("xl/worksheets/sheet2.xml")!.Open();var rows=XDocument.Load(source).Descendants(ns+"row").ToArray();Check(rows.Length==exportSnapshot.Records.Count+1,"workbook exports complete snapshot");
  Check(!rows.SelectMany(x=>x.Descendants(ns+"f")).Any(),"no formulas in record text");
 }
 Reject(()=>RecordAuditExport.Workbook(exportSnapshot with{Records=exportSnapshot.Records.Take(1).ToArray()}),"truncated export rejected");
 Reject(()=>RecordAuditExport.Csv(exportSnapshot with{History=new Dictionary<string,IReadOnlyList<ReviewEvent>>() }),"history mismatch rejected");
 var template=exportSnapshot.Records[0];string raw="=HYPERLINK(\"https://example.invalid\",\"SYNTHETIC\")"+new string('\u0001',32700)+"😀末尾";
 var special=template with{RawText=raw,GroupName="  =SYNTHETIC",NativeIdentity=null};var specialSnapshot=new RecordAuditSnapshot(all,AuditSelection.All,new(1,1,0,0),[special with{ExcludedFromReports=false,ReviewStatus=ReviewStatus.Unreviewed}],new Dictionary<string,IReadOnlyList<ReviewEvent>>{{special.Id,[]}},now);
 using(var zip=new ZipArchive(new MemoryStream(RecordAuditExport.Workbook(specialSnapshot))))
 {
  using var stream=zip.GetEntry("xl/worksheets/sheet2.xml")!.Open();var doc=XDocument.Load(stream);XNamespace ns=doc.Root!.Name.Namespace;var cells=doc.Descendants(ns+"row").Last().Elements(ns+"c").ToArray();
  var rawColumns=doc.Descendants(ns+"row").First().Elements(ns+"c").Select((c,i)=>(Cell:c,Index:i)).Where(x=>x.Cell.Value.StartsWith("原文分段",StringComparison.Ordinal)).Select(x=>cells[x.Index]).ToArray();
  Check(string.Concat(rawColumns.Select(x=>x.Element(ns+"is")!.Value))==raw.Replace("\u0001","\\u0001",StringComparison.Ordinal),"long XML-control raw text fully preserved in multiple cells");
  Check(rawColumns.All(x=>x.Element(ns+"is")!.Value.Length<=32767)&&!doc.Descendants(ns+"f").Any(),"cell limits and formula safety");
 }
 Check(RecordAuditExport.Csv(specialSnapshot).Contains("\"'=HYPERLINK",StringComparison.Ordinal),"CSV formula prefix safely neutralized");
 var batch=Enumerable.Range(0,120).Select(i=>template with{Id="SYNTHETIC_BATCH_"+i,Fingerprint="SYNTHETIC_BATCH_"+i,NativeIdentity=null,Origin=MessageOrigin.Synthetic,ExcludedFromReports=false,ReviewStatus=ReviewStatus.Unreviewed}).ToArray();store.AddBatch(batch);Check(store.GetAuditSnapshot(all).Records.Count>100,"snapshot not limited by visible rows");
 var oldEvent=new ReviewEvent("legacy","legacy",now,"旧操作",Recognition.Unknown("旧"),Recognition.Unknown("旧"),null);Check(RecordAudit.HistoryText(oldEvent).Contains("旧记录未保存",StringComparison.Ordinal),"legacy history not assigned invented states");
 var recheck=service.Submit("SYNTHETIC initial-proof","核对保留",MessageOrigin.Synthetic).Message;
 store.SaveRule(new("audit-proof","合成分类规则","合成后加类别",["initial-proof"]));
 var reclassified=service.Reclassify(recheck.Id,recheck.Revision);
 Check(!reclassified.Automatic.IsRecognized&&reclassified.Current.Category=="合成后加类别","reclassify preserves first automatic result");
 reclassified=service.Review(recheck.Id,ReviewStatus.Confirmed,null,null,null,null,false,expectedRevision:reclassified.Revision);
 var undone=service.UndoReview(recheck.Id,reclassified.Revision);
 Check(!undone.Automatic.IsRecognized&&undone.Current.Category=="合成后加类别"&&undone.ReviewStatus==ReviewStatus.Unreviewed,"undo preserves initial result while recomputing current");
 Reject(()=>store.CommitReview(undone,undone with{Automatic=undone.Current},"合成改写初始",false),"storage rejects first-result replacement");
 string legacy=Path.Combine(root,"legacy-v2.db");var legacyStore=new MessageStore(legacy);var oldMessage=new MessageService(legacyStore).Submit("普通旧记录","合成旧库",MessageOrigin.Synthetic).Message;
 using(var c=new SqliteConnection("Data Source="+legacy+";Pooling=False")){c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Payload FROM Messages;";var json=JsonNode.Parse((string)q.ExecuteScalar()!)!;foreach(string key in new[]{"ExcludedFromReports","DispositionNote","DispositionAt","AuditState","AuditLabel","SourceEvidence","IsHumanReviewed"})json.AsObject().Remove(key);q.CommandText="UPDATE Messages SET Payload=$payload;PRAGMA user_version=2;";q.Parameters.AddWithValue("$payload",json.ToJsonString());q.ExecuteNonQuery();}
 var upgraded=new MessageStore(legacy);Check(upgraded.Find(oldMessage.Id)?.AuditState==RecordAuditState.Pending,"v2 data defaults safely to pending");
 string backup=Directory.GetFiles(root,"legacy-v2.db.pre-audit-v2-*.db").Single();using(var c=new SqliteConnection("Data Source="+backup+";Mode=ReadOnly;Pooling=False")){c.Open();using var q=c.CreateCommand();q.CommandText="PRAGMA user_version;";Check(Convert.ToInt32(q.ExecuteScalar())==2,"migration backup retains schema2");}
 new MessageStore(legacy);Check(Directory.GetFiles(root,"legacy-v2.db.pre-audit-v2-*.db").Length==1,"migration retry does not duplicate backups");
 store.SaveAutoReceiveConfiguredGroups(false);store.RestoreBackup(backup);Check(store.Stats().Total==1&&!store.AutoReceiveConfiguredGroups(),"v2 restore upgrades with automatic reception off");Check(!Directory.GetFiles(root,"*.restore-*.db*").Any(),"restore staging and its migration backup cleaned");
 // Amount export reuses board inclusion rules and one transaction snapshot.
 var amountStore=new MessageStore(Path.Combine(root,"amount-report.db"));var amountService=new MessageService(amountStore);
 amountService.Submit("07.19各20米","合成金额群",MessageOrigin.Synthetic);amountService.Submit("07.19各20元","合成金额群",MessageOrigin.Synthetic);
 amountService.Submit("01/0.1","合成金额群",MessageOrigin.Synthetic);amountService.Submit("平特1-2尾各500","合成金额群",MessageOrigin.Synthetic);
 amountService.Submit("=SUM(1,1)","合成金额群",MessageOrigin.Synthetic);
 var excludedAmount=amountService.Submit("49/999","合成金额群",MessageOrigin.Synthetic).Message;amountStore.SetReportDisposition(excludedAmount.Id,excludedAmount.Revision,true,"合成排除");
 var correctedAmount=amountService.Submit("11/30","合成金额群",MessageOrigin.Synthetic).Message;amountService.Review(correctedAmount.Id,ReviewStatus.Corrected,"号码","11","40","合成纠正",false);
 var instant=DateTimeOffset.Now;var recognizedOne=NumberAmountParser.Parse("02/15");var recognizedTwo=NumberAmountParser.Parse("02/25");
 var amountSession=Guid.NewGuid();long amountUnix=instant.ToUnixTimeSeconds();
 amountStore.SaveMonitor(new(ConversationKind.Group,"one_amount@chatroom","同名合成群",MonitorPreference.Enabled),null);amountStore.SaveMonitor(new(ConversationKind.Group,"two_amount@chatroom","同名合成群",MonitorPreference.Enabled),null);
 amountService.SubmitNative(new(amountSession,"one_amount@chatroom",1,1234567890123456789UL,(uint)amountUnix,0x7bff,"02/15",instant),new(amountSession,"one_amount@chatroom",1,amountUnix-1));
 amountService.SubmitNative(new(amountSession,"two_amount@chatroom",1,1234567890123456790UL,(uint)amountUnix,0x7bff,"02/25",instant),new(amountSession,"two_amount@chatroom",1,amountUnix-1));
 var duplicateItems=recognizedOne with{Items=[new("03",10),new("03",10)]};amountStore.AddBatch([new("amount_duplicate","amount_duplicate","合成金额群","03.03各10",MessageOrigin.Synthetic,instant,duplicateItems,duplicateItems)]);
 var amountSnapshot=amountStore.GetAuditSnapshot(all);var amountBytes=AmountReportExport.Workbook(amountSnapshot);
 using(var book=ReadBook(amountBytes)){
  XNamespace n="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
  XDocument Sheet(int index){using var input=book.GetEntry($"xl/worksheets/sheet{index}.xml")!.Open();return XDocument.Load(input);}
  XElement Cell(XDocument doc,string cell)=>doc.Descendants(n+"c").Single(x=>(string?)x.Attribute("r")==cell);
  Check(book.GetEntry("xl/worksheets/sheet6.xml")!=null,"six amount-report worksheets linked");
  var numberSheet=Sheet(2);Check(Cell(numberSheet,"A2").Value=="01"&&(string?)Cell(numberSheet,"A2").Attribute("t")=="inlineStr","leading-zero numbers kept as text");
  Check(Cell(numberSheet,"B2").Value=="0.1"&&Cell(numberSheet,"B51").Value=="160.1"&&Cell(numberSheet,"B50").Value=="0","amount export uses decimals corrected fields and report exclusion");
  Check(Cell(Sheet(3),"B12").Value=="1000"&&Cell(Sheet(3),"B3").Value=="500","tails are independent groups without number expansion");
  Check(Sheet(4).Descendants(n+"row").Count(x=>x.Value.Contains("同名合成群"))==2,"same-name conversations exported by stable ID");
  var details=Sheet(5);Check(details.Descendants(n+"row").Count()==11&&details.Descendants(n+"c").Any(x=>x.Value=="1234567890123456789"&&(string?)x.Attribute("t")=="inlineStr"),"all item rows and long message IDs retained");
  Check(details.Descendants(n+"c").Where(x=>((string?)x.Attribute("r"))?.StartsWith("I")==true).Skip(1).All(x=>x.Attribute("t")==null),"amount cells are numeric");
  Check(Sheet(6).Descendants(n+"row").Count()==4&&!Sheet(6).Descendants(n+"f").Any()&&Sheet(6).Root!.Value.Contains("=SUM(1,1)"),"unclassified excluded and repeated-target rows preserved as literal text");
 }
 amountService.Submit("49/100","合成金额群",MessageOrigin.Synthetic);using(var frozenAmount=ReadBook(AmountReportExport.Workbook(amountSnapshot))){using var input=frozenAmount.GetEntry("xl/worksheets/sheet2.xml")!.Open();Check(XDocument.Load(input).Descendants().Single(x=>x.Name.LocalName=="c"&&(string?)x.Attribute("r")=="B50").Value=="0","captured report does not include later messages");}
 Reject(()=>AmountReportExport.Workbook(amountSnapshot with{Records=amountSnapshot.Records.Take(1).ToArray()}),"truncated amount snapshot refused");Reject(()=>AmountReportExport.Workbook(amountStore.GetAuditSnapshot(all,AuditSelection.Reviewed)),"state-only snapshot cannot masquerade as full amount report");
 var longRecord=amountSnapshot.Records.Single(x=>x.RawText=="=SUM(1,1)");var longSnapshot=amountSnapshot with{Records=amountSnapshot.Records.Select(x=>x.Id==longRecord.Id?x with{RawText="=SUM(1,1)\u0001"+new string('中',40000)}:x).ToArray()};
 using(var longBook=ReadBook(AmountReportExport.Workbook(longSnapshot))){using var input=longBook.GetEntry("xl/worksheets/sheet6.xml")!.Open();var content=XDocument.Load(input);Check(content.Root!.Value.Contains("原文分段2")&&content.Root!.Value.Contains("\\u0001"),"long and XML-unsafe raw text remain complete and visible");}
 static ZipArchive ReadBook(byte[] bytes)=>new(new MemoryStream(bytes),ZipArchiveMode.Read);
 Console.WriteLine(JsonSerializer.Serialize(new{Success=true,Checks=checks,SyntheticOnly=true,RealWeChatStarted=false,LiveDataTouched=false}));
}
finally {string temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;if(!Path.GetFullPath(root).StartsWith(temp,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(root).StartsWith("RecordAuditTests-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe cleanup");if(Directory.Exists(root))Directory.Delete(root,true);}
