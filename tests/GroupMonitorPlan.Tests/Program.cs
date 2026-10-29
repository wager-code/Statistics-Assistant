using MessageAssistant.Core;
using MessageAssistant.Receiving;
using MessageAssistant.Storage;
int count=0;void Check(bool ok){if(!ok)throw new Exception("Monitor plan check failed");count++;}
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
