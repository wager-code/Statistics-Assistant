using MessageAssistant.Core;
using MessageAssistant.Receiving;
using MessageAssistant.Storage;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
if(args.Length==4&&args[0]=="--watch-account-validation"&&args[1]=="--approved-account-identity"&&args[2]=="--host-directory"){await AccountLiveValidation.RunAsync(args[3]);return;}
if(args.Length==2&&args[0]=="--verify-account-helper"){
 using var ownProcess=Process.GetCurrentProcess();bool refused=false;
 try{await AccountProbeRunner.ReadAsync(Path.GetFullPath(args[1]),new(ownProcess.Id,ownProcess.StartTime.ToUniversalTime().Ticks),CancellationToken.None);}
 catch(InvalidOperationException ex)when(ex.Message=="账号观察未取得数据，子进程退出码 4。"){refused=true;}
 if(!refused)throw new InvalidOperationException("Account helper did not safely reject a foreign process");
 Console.WriteLine("PASS account helper fingerprint, private-pipe launch and foreign-process rejection; no WeChat read.");return;
}
if(args.SequenceEqual(new[]{"--probe-current-account","--approved-account-identity"})){
 try{
  var client=await new WeChatProcessLocator().FindAsync()??throw new InvalidOperationException("Unique client required");
  using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));var probe=new WeChatAccountProbe();var accountProbe=await probe.ReadAsync(client,timeout.Token);
  Console.WriteLine(JsonSerializer.Serialize(new{accountProbe.ProfilePresent,accountProbe.ProfileIdentifierValid,accountProbe.ContactDirectories,accountProbe.Complete,accountProbe.IsCandidate,accountProbe.UnreadableHandles,accountProbe.UnreadableDiskPaths,RawIdentityPrinted=false,DatabaseContentsRead=false,HooksInstalled=false,ProductionLoginIdentityVerified=false}));
 }catch(Exception ex){Environment.ExitCode=1;Console.WriteLine(JsonSerializer.Serialize(new{Success=false,Error=ex is InvalidOperationException or InvalidDataException?ex.Message:ex.GetType().Name,RawIdentityPrinted=false}));}return;
}
if(args.Length is 3 or 4 && args[0]=="--read-live-group-names"&&args[2]=="--approved-known-group-names"&&(args.Length==3||args[3]=="--apply-to-assistant")){
 // The unbound local database may belong to a different logged-in account.
 // Never use its saved IDs as the current client's contact-query allowlist.
 Environment.ExitCode=1;
 Console.WriteLine(JsonSerializer.Serialize(new{Success=false,Error="旧诊断入口已停用：未绑定的历史群ID不能用于查询当前微信。请使用本轮已确认账号的群目录流程。",NamesPrinted=false,HistoryRead=false,KeysExtracted=false,UserDatabaseRead=false,NativeReaderStarted=false}));
 return;
}
if(args.Length!=0)throw new ArgumentException("Unknown diagnostic arguments");
int count=0;void Check(bool ok){if(!ok)throw new Exception("Monitor plan check failed");count++;}
void InvalidGroups(string[] ids){bool rejected=false;try{GroupDirectoryRunner.ValidateKnownGroups(ids);}catch(ArgumentException){rejected=true;}Check(rejected);}
var knownGroups=new[]{"one@chatroom","two@chatroom"};var snapshot=GroupDirectoryRunner.ValidateKnownGroups(knownGroups);knownGroups[0]="changed@chatroom";Check(snapshot[0]=="one@chatroom");
InvalidGroups([]);InvalidGroups(["one@chatroom","one@chatroom"]);InvalidGroups(["wxid_friend"]);InvalidGroups(["one@chatroom' OR 1=1"]);InvalidGroups(Enumerable.Range(0,513).Select(x=>$"{x}@chatroom").ToArray());
DateTimeOffset At(long value)=>DateTimeOffset.FromUnixTimeSeconds(value);
var enabled=new MonitorTarget(ConversationKind.Group,"one@chatroom","One",MonitorPreference.Enabled);
var other=new MonitorTarget(ConversationKind.Group,"two@chatroom","Two");
var direct=new MonitorTarget(ConversationKind.Direct,"wxid_person","Private",MonitorPreference.Enabled);
var directory=new AutomaticDirectoryPolicy();
Check(!directory.TryBegin(0,100,false));Check(!directory.TryBegin(10,0,false));
Check(!directory.TryBegin(10,100,true));Check(directory.TryBegin(10,100,false));
Check(!directory.TryBegin(10,100,false));Check(directory.TryBegin(10,200,false));
Check(directory.TryBegin(20,200,false));Check(!directory.TryBegin(20,200,false));
var plan=new GroupMonitorPlan(At(1000));var initial=plan.Reconcile([enabled,other,direct],true,At(1005));
Check(initial.Groups.Length==1&&initial.Groups[0].RoomId==enabled.TargetId);Check(initial.Groups[0].SinceUnix==1000);
Check(ReferenceEquals(initial,plan.Reconcile([enabled with{DisplayName="Renamed"},other,direct],true,At(1006))));
var frame=new IdentityPreviewFrame(initial.Session,1,enabled.TargetId,1,123,1001,0x7bff,"07/20");
Check(plan.Inspect(frame,At(1010))==IdentityDecision.Candidate);Check(plan.Inspect(frame with{SentUnix=999},At(1010))==IdentityDecision.Historical);
Check(plan.Inspect(frame with{RoomId=other.TargetId},At(1010))==IdentityDecision.NotSelected);
var paused=plan.Reconcile([enabled with{Preference=MonitorPreference.Paused},other],true,At(1011));Check(paused.Groups.Length==0);Check(plan.Inspect(frame,At(1011))==IdentityDecision.NotSelected);
var resumed=plan.Reconcile([enabled,other],true,At(1020));Check(resumed.Groups[0].Epoch==2&&resumed.Groups[0].SinceUnix==1021);Check(plan.Inspect(frame,At(1022))==IdentityDecision.StaleGrant);Check(plan.Inspect(frame with{Epoch=2,SentUnix=1020},At(1022))==IdentityDecision.Historical);Check(plan.Inspect(frame with{Epoch=2,SentUnix=1021},At(1022))==IdentityDecision.Candidate);
Check(plan.Reconcile([enabled,other],false,At(1030)).Groups.Length==0);Check(plan.Inspect(frame,At(1031))==IdentityDecision.NotSelected);
var restarted=plan.Reconcile([enabled,other],true,At(1040));Check(restarted.Groups[0].Epoch==3);
plan.Close();Check(plan.Inspect(frame,At(1041))==IdentityDecision.WrongSession);
var temporary=Path.Combine(Path.GetTempPath(),"MonitorPlanTests-"+Guid.NewGuid().ToString("N"));
try{var store=new MessageStore(Path.Combine(temporary,"messages.db"));store.SaveMonitor(enabled,null);store.SaveMonitor(other,null);store.SaveMonitor(direct,null);Check(store.AutoReceiveConfiguredGroups());var firstLaunch=new GroupMonitorPlan(At(2000));var firstSelection=firstLaunch.Reconcile(store.MonitorTargets(),store.AutoReceiveConfiguredGroups(),At(2000));Check(firstSelection.Groups.Length==1);var reopenedStore=new MessageStore(store.DatabasePath);var nextLaunch=new GroupMonitorPlan(At(3000));var restored=nextLaunch.Reconcile(reopenedStore.MonitorTargets(),reopenedStore.AutoReceiveConfiguredGroups(),At(3000));Check(restored.Session!=firstSelection.Session&&restored.Groups.Length==1&&restored.Groups[0].SinceUnix==3000);store.SaveAutoReceiveConfiguredGroups(false);Check(new GroupMonitorPlan(At(4000)).Reconcile(new MessageStore(store.DatabasePath).MonitorTargets(),store.AutoReceiveConfiguredGroups(),At(4000)).Groups.Length==0);Check(store.Stats().Total==0);}
finally{var resolved=Path.GetFullPath(temporary);var tempRoot=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;if(!resolved.StartsWith(tempRoot,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(resolved).StartsWith("MonitorPlanTests-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe test cleanup path");if(Directory.Exists(resolved))Directory.Delete(resolved,true);}
Console.WriteLine($"PASS {count} synthetic startup/whitelist/pause/restore checks, including SQLite configuration reopen; no live receiver or message writes.");
Console.WriteLine($"PASS {await MonitoringModuleTests.RunAsync()} headless monitoring module checks; no WinUI, real transport or user database.");
Console.WriteLine($"PASS {AccountModuleTests.Run()} synthetic account workspace/generation checks; production account identity is not verified.");
Console.WriteLine($"PASS {await AccountRoutingTests.RunAsync()} synthetic account routing/metadata/validation checks; no production login-switch claim.");
Console.WriteLine($"PASS {await ClientSelectionTests.RunAsync()} multiple-client selection/generation/race/isolation checks; no real receiver.");
Console.WriteLine($"PASS {await DirectoryWorkflowTests.RunAsync()} staged directory freshness/cancel/timeout checks; no live reader.");
Console.WriteLine($"PASS {await AlertWorkflowTests.Run()} keyword alert/outbox/quiet-hours checks; no OS notifications.");
Console.WriteLine($"PASS {await PrivateWorkflowTests.Run()} synthetic private whitelist/model/storage checks; production private reception remains disabled.");
