using System.Text.Json;
using System.IO.Compression;
using System.Xml.Linq;
using MessageAssistant.Core;
using MessageAssistant.Storage;

internal static class ReconciliationTests
{
 public static void Run(Action<string,Action> test,Action<bool,string> check,Action<Action> reject,Func<(MessageStore Store,MessageService Service)> fresh)
 {
  void C(bool value,string why="reconciliation assertion")=>check(value,why);
  var filter=new OverviewFilter(null,"合成对账",IncludeSynthetic:true);
  test("Local reconciliation freezes totals without saving duplicate message bodies",()=>{
   var (store,service)=fresh();var row=service.Submit("49/20","SYNTHETIC",MessageOrigin.Synthetic).Message;service.Submit("合成普通消息","SYNTHETIC",MessageOrigin.Synthetic);
   var saved=store.SaveReconciliation(filter);C(!saved.Existing&&saved.Snapshot.Total==2&&saved.Snapshot.Included==1&&saved.Snapshot.Amount==20&&store.ReconciliationMatchesCurrent(saved.Snapshot));
   C(!JsonSerializer.Serialize(saved.Snapshot,AssistantJson.Options).Contains("49/20"));
   C(store.SaveReconciliation(filter).Existing&&store.Reconciliations().Count==1);
   service.Review(row.Id,ReviewStatus.Corrected,"号码","49","30","合成纠正",false);
   C(!store.ReconciliationMatchesCurrent(saved.Snapshot)&&store.Reconciliations().Single().Amount==20);
   var revised=store.SaveReconciliation(filter).Snapshot;C(revised.Amount==30&&revised.Id!=saved.Snapshot.Id);
   var reopened=new MessageStore(store.DatabasePath);C(reopened.Reconciliations().Count==2&&reopened.Reconciliations().Single(x=>x.Id==saved.Snapshot.Id).Amount==20);
   C(reopened.DeleteRecords([new(row.Id,1)])==1&&reopened.Reconciliations().Single(x=>x.Id==saved.Snapshot.Id).Amount==20,"range delete preserves frozen totals");
   var workbook=saved.Snapshot.Workbook();C(workbook.Length>1000);
   using(var zip=new ZipArchive(new MemoryStream(workbook))){
    XDocument Xml(string name){using var stream=zip.GetEntry(name)!.Open();return XDocument.Load(stream);}
    XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    C(Xml("xl/workbook.xml").Descendants(ns+"sheet").Count()==3,"snapshot workbook has exactly three summary sheets");
    var sheet=Xml("xl/worksheets/sheet2.xml");var cells=sheet.Descendants(ns+"c").ToDictionary(x=>(string)x.Attribute("r")!);
    C((string?)cells["A2"].Attribute("t")=="inlineStr"&&cells["A2"].Value=="01","snapshot preserves leading zero as text");
    C(cells["B50"].Element(ns+"v")!.Value=="20"&&(string?)cells["B50"].Attribute("t")!="inlineStr","snapshot amount remains numeric and frozen");
   }
   reject(()=>store.DeleteReconciliation(saved.Snapshot.Id,new string('0',64)));C(store.Reconciliations().Count==2);
   store.DeleteReconciliation(saved.Snapshot.Id,saved.Snapshot.Digest);C(store.Reconciliations().Count==1&&store.Stats().Total==1);
   store.ClearMessages();C(store.Reconciliations().Count==0);
  });
  test("Reconciliation snapshots keep exact scope and detect damaged amounts and account mismatches",()=>{
   var (store,service)=fresh();service.Submit("澳门特码01各10","A",MessageOrigin.ManualInput);service.Submit("新澳特码01各20","A",MessageOrigin.ManualInput);
   var saved=store.SaveReconciliation(filter with{Market="新澳门",IncludeSynthetic=false}).Snapshot;C(saved.Amount==20&&saved.Total==1);
   bool wrongOwner=false;try{saved.Validate("another-account");}catch(InvalidDataException){wrongOwner=true;}C(wrongOwner);
   bool corrupt=false;try{(saved with{Numbers=saved.Numbers.Select((x,i)=>i==0?x with{Amount=999}:x).ToArray()}).Validate(saved.AccountScope);}catch(InvalidDataException){corrupt=true;}C(corrupt);
   string backup=Path.Combine(Path.GetDirectoryName(store.DatabasePath)!,Guid.NewGuid().ToString("N")+".backup.db");store.Backup(backup);
   store.ClearMessages();store.SaveAutoReceiveConfiguredGroups(false);store.RestoreBackup(backup);C(store.Reconciliations().Single().Amount==20&&store.Stats().Total==2);
  });
 }
}
