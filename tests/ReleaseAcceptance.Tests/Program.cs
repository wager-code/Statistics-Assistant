using System.Text;
using System.Text.Json;
using MessageAssistant.Core;
using MessageAssistant.Storage;

using Microsoft.Data.Sqlite;
using System.Diagnostics;

// This child only touches a parent-owned temporary fixture. Termination tests
// SQLite recovery without crashing the real assistant or Windows/WeChat.
if(args.Length==2&&args[0]=="--crash-transaction")
{
    string fixture=Path.GetFullPath(args[1]),temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
    if(!fixture.StartsWith(temp,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(fixture).StartsWith("ReleaseAcceptance-",StringComparison.Ordinal)||(File.GetAttributes(fixture)&FileAttributes.ReparsePoint)!=0||File.ReadAllText(Path.Combine(fixture,".crash-test-owner"))!="owned synthetic SQLite recovery fixture")throw new InvalidOperationException("Crash fixture ownership missing");
    using var connection=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(fixture,"crash-fixture.db"),Mode=SqliteOpenMode.ReadWrite,Pooling=false}.ToString());connection.Open();
    using var transaction=connection.BeginTransaction();using var update=connection.CreateCommand();update.Transaction=transaction;update.CommandText="UPDATE Messages SET Body='SYNTHETIC_UNCOMMITTED';";update.ExecuteNonQuery();
    Console.WriteLine("TX_OPEN");Console.Out.Flush();await Task.Delay(Timeout.Infinite);return;
}

int checks=0;var cases=new List<object>();
void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);checks++;}
void Reject(Action action,string name){try{action();}catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or InvalidDataException or SqliteException){checks++;return;}throw new Exception("FAIL "+name);}
byte[] Utf(string text)=>Encoding.UTF8.GetBytes(text);
var root=Path.Combine(Path.GetTempPath(),"ReleaseAcceptance-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
try
{
    var txt=TextImport.Parse(".txt",Utf("\uFEFF49/20\r\n\r\n普通消息"));Check(txt.Count==2&&txt[0].Text=="49/20","UTF8 BOM and blank TXT lines");
    var csv=TextImport.Parse(".csv",Utf("text,group,time\r\n\"07,19各20米\",测试,2026-10-29T09:00:00+08:00\r\n\"普通\r\n\"\"引号\"\"消息\",测试,"));
    Check(csv.Count==2&&csv[1].Text=="普通\r\n\"引号\"消息","CSV commas quotes multiline preserved");Check(csv[0].At?.Offset==TimeSpan.FromHours(8),"CSV timestamp timezone");
    Check(TextImport.Parse(".csv",Utf("正文,群组\n49/20,测试"))[0].Group=="测试","Chinese CSV headers");
    var json=TextImport.Parse(".json",Utf("[{\"text\":\"49/20\",\"group\":\"测试\",\"time\":\"2026-10-29T01:00:00Z\"}]"));Check(json[0].At==csv[0].At,"JSON timezone equivalence");
    foreach(var bad in new[]{"text,group\n\"unterminated,x","text,text\na,b","text,other\na,b","text,group\na,b,c","text\n\"a\"b","text,time\na,2026-10-29 09:00"})Reject(()=>TextImport.Parse(".csv",Utf(bad)),"invalid CSV rejected");
    foreach(var bad in new[]{"{}","[1]","[{\"text\":7}]","[{\"text\":\"x\",\"RawText\":\"y\"}]","[{\"text\":\"\"}]"})Reject(()=>TextImport.Parse(".json",Utf(bad)),"invalid JSON rejected");
    Reject(()=>TextImport.Parse(".txt",[0xff,0xfe]),"invalid UTF8 rejected");Reject(()=>TextImport.Parse(".txt",new byte[TextImport.MaxBytes+1]),"file byte limit");
    Reject(()=>TextImport.Parse(".txt",Utf(string.Join('\n',Enumerable.Repeat("x",10001)))),"message count limit");
    var store=new MessageStore(Path.Combine(root,"imports.db"));var service=new MessageService(store);
    Check(service.Import(csv).Count==2&&store.Stats().Total==2,"import all messages transaction");
    Check(service.Import(csv).All(x=>x.Duplicate)&&store.Stats().Total==2,"repeat import deduplicated");
    Check(store.Query(limit:-1).All(x=>x.Origin==MessageOrigin.ImportedText&&x.NativeIdentity is null),"import cannot forge native identity");
    long before=store.Stats().Total;Reject(()=>service.Import([csv[0],new(3,"","测试",null)]),"late invalid row aborts batch");Check(store.Stats().Total==before,"invalid batch no partial writes");
    var export=JsonSerializer.Serialize(new{Messages=store.Query(limit:-1)},AssistantJson.Options);
    Check(service.Import(TextImport.Parse(".json",Utf(export))).All(x=>x.Duplicate),"own JSON export text import roundtrip");
    var learned=service.Import([new(1,"人工样本","经验群",DateTimeOffset.UtcNow)]).Single().Message;
    service.Review(learned.Id,ReviewStatus.Corrected,"人工类别",null,null,null,true);
    var learned2=service.Import([new(2,"人工样本","经验群",DateTimeOffset.UtcNow.AddMinutes(1))]).Single().Message;
    Check(learned2.Current.Method==RecognitionMethod.HumanMemory,"import correction learned across different timestamps");
    service.Review(learned2.Id,ReviewStatus.Corrected,"更新类别",null,null,null,true);
    Check(store.Memories().Count(x=>x.Fingerprint==learned2.ExperienceFingerprint)==1,"latest correction replaces old experience");
    cases.Add(new{Case="Import",Passed=true});

    store.SaveMonitor(new(ConversationKind.Group,"fixture@chatroom","备份合成群",MonitorPreference.Enabled),null);
    string backup=Path.Combine(root,"backup.db");store.Backup(backup);long saved=store.Stats().Total;
    service.Submit("11/30","later",MessageOrigin.Synthetic);
    Reject(()=>store.RestoreBackup(backup),"restore while auto receive enabled rejected");
    store.SaveAutoReceiveConfiguredGroups(false);string preserved=store.RestoreBackup(backup);
    Check(File.Exists(preserved)&&store.Stats().Total==saved,"restore data and preserve pre-restore backup");
    Check(!store.AutoReceiveConfiguredGroups()&&store.MonitorTargets().Single().IsEnabled,"restored intent retained but auto reception off");
    string resumedBackup=store.RestoreBackup(backup,resumeConfiguredReception:true);
    Check(store.AutoReceiveConfiguredGroups()&&store.MonitorTargets().Single().IsEnabled&&File.Exists(resumedBackup),"legacy restore flag remains compatible with historical backups");
    store.SaveAutoReceiveConfiguredGroups(false);
    Check(store.Memories().Count==1,"restore human experience");
    var old=new MessageStore(preserved);Check(old.Stats().Total==saved+1,"rollback backup includes prior newer record");
    File.WriteAllText(Path.Combine(root,"invalid.db"),"not sqlite");Reject(()=>store.RestoreBackup(Path.Combine(root,"invalid.db")),"corrupt restore rejected");Check(store.Stats().Total==saved,"corrupt restore leaves data intact");
    string foreign=Path.Combine(root,"foreign.db");using(var c=new SqliteConnection("Data Source="+foreign+";Pooling=False")){c.Open();using var q=c.CreateCommand();q.CommandText="CREATE TABLE Other(X);PRAGMA user_version=2;";q.ExecuteNonQuery();}
    Reject(()=>store.RestoreBackup(foreign),"foreign database rejected");Check(store.Stats().Total==saved,"foreign restore leaves data intact");
    Reject(()=>store.RestoreBackup(store.DatabasePath),"self restore rejected");
    using(var lease=WorkspaceLocation.Acquire(Path.Combine(root,"lease")))Reject(()=>WorkspaceLocation.Acquire(Path.Combine(root,"lease")),"second instance same workspace rejected");
    using(var lease=WorkspaceLocation.Acquire(Path.Combine(root,"lease")))Check(lease.CanWrite,"workspace released on close");
    Check(WorkspaceLocation.Resolve(root,Path.Combine(root,"profile"),false)!=WorkspaceLocation.Resolve(root,Path.Combine(root,"profile"),true),"installed and portable data separated");
    cases.Add(new{Case="BackupRestore",Passed=true});

    var concurrentStore=new MessageStore(Path.Combine(root,"concurrent.db"));
    var writers=Enumerable.Range(0,4).Select(_=>new MessageService(new MessageStore(concurrentStore.DatabasePath))).ToArray();
    int concurrentAdds=0,concurrentDuplicates=0;
    await Task.WhenAll(Enumerable.Range(0,4).Select(worker=>Task.Run(()=>{
        for(int i=0;i<300;i++){
            var draft=writers[worker].PreviewPaste("01/1","SYNTHETIC "+worker,true);
            if(!writers[worker].CommitPaste(draft).Single().Duplicate)Interlocked.Increment(ref concurrentAdds);
            if(writers[worker].CommitPaste(draft).Single().Duplicate)Interlocked.Increment(ref concurrentDuplicates);
        }
    })));
    Check(concurrentAdds==1200&&concurrentDuplicates==1200&&concurrentStore.Stats().Total==1200&&concurrentStore.GetOverviewWorkspace(new(null,"concurrent")).Numbers.NumberAmount==1200,"parallel manual batch confirmation is idempotent and preserves amount");
    cases.Add(new{Case="ConcurrentManualSQLite",Writers=4,Messages=1200,Duplicates=1200,Passed=true});
    var crashStore=new MessageStore(Path.Combine(root,"crash-fixture.db"));var crashService=new MessageService(crashStore);var baseline=crashService.Submit("01/10","SYNTHETIC",MessageOrigin.ManualInput).Message;
    File.WriteAllText(Path.Combine(root,".crash-test-owner"),"owned synthetic SQLite recovery fixture");
    string childExecutable=Environment.ProcessPath??throw new InvalidOperationException("Test host path missing");
    var childStart=new ProcessStartInfo(childExecutable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
    if(string.Equals(Path.GetFileNameWithoutExtension(childExecutable),"dotnet",StringComparison.OrdinalIgnoreCase))childStart.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
    childStart.ArgumentList.Add("--crash-transaction");childStart.ArgumentList.Add(root);
    using(var child=Process.Start(childStart)??throw new InvalidOperationException("Synthetic child not started")){
        try{using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));string? ready=await child.StandardOutput.ReadLineAsync(timeout.Token);Check(ready=="TX_OPEN","owned child opened transaction before termination");child.Kill();await child.WaitForExitAsync(timeout.Token);}
        finally{if(!child.HasExited){child.Kill();child.WaitForExit(5000);}}
    }
    var recovered=new MessageStore(crashStore.DatabasePath);Check(recovered.Find(baseline.Id)!.RawText==baseline.RawText&&recovered.Stats().Total==1,"uncommitted process termination retains prior record");
    using(var verify=new SqliteConnection("Data Source="+crashStore.DatabasePath+";Pooling=False")){verify.Open();using var q=verify.CreateCommand();q.CommandText="PRAGMA integrity_check;";Check(q.ExecuteScalar()?.ToString()=="ok","recovered SQLite integrity");q.CommandText="SELECT Body FROM Messages;";Check(q.ExecuteScalar()?.ToString()==baseline.RawText,"uncommitted SQL field rolled back");}
    cases.Add(new{Case="OwnedProcessTermination",UncommittedTransactionRolledBack=true,DatabaseIntegrity=true,Passed=true,RealApplicationKilled=false});
    Console.WriteLine(JsonSerializer.Serialize(new{Success=true,Checks=checks,SyntheticOnly=true,Cases=cases,RealWeChatStarted=false},AssistantJson.Options));
}
finally
{
    string allowed=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
    if(!Path.GetFullPath(root).StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(root).StartsWith("ReleaseAcceptance-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe cleanup");
    if(Directory.Exists(root))Directory.Delete(root,true);
}
