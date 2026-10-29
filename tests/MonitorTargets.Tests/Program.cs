using MessageAssistant.Core;
using MessageAssistant.Storage;
int checks=0;void Check(bool ok,string title){if(!ok)throw new Exception("FAIL "+title);checks++;}
void Invalid(MonitorTarget value){bool failed=false;try{MonitorTarget.Validate(value);}catch(ArgumentException){failed=true;}Check(failed,"invalid target rejected");}
var group=new MonitorTarget(ConversationKind.Group,"synthetic@chatroom","合成群");var direct=new MonitorTarget(ConversationKind.Direct,"wxid_synthetic","合成私聊");
MonitorTarget.Validate(group);MonitorTarget.Validate(direct);
Check(!group.IsEnabled&&!direct.IsEnabled,"discovery and direct-user add default closed");
Invalid(group with{TargetId="群昵称"});Invalid(direct with{TargetId="synthetic@chatroom"});Invalid(direct with{TargetId="某个昵称"});Invalid(direct with{TargetId=""});Invalid(group with{Kind=(ConversationKind)99});
Check(!(group with{Preference=MonitorPreference.Enabled}).Matches(ConversationKind.Direct,group.TargetId,true),"group enable never authorizes private chat");
var enabledDirect=direct with{Preference=MonitorPreference.Enabled};
Check(enabledDirect.Matches(ConversationKind.Direct,direct.TargetId,true)&&!enabledDirect.Matches(ConversationKind.Group,direct.TargetId,true),"private chat selection is peer conversation, not group sender filter");
Check(!enabledDirect.Matches(ConversationKind.Direct,"WXID_synthetic",true)&&!enabledDirect.Matches(ConversationKind.Direct,direct.TargetId,false),"exact ID and live authorization required");
Check(!(enabledDirect with{Preference=MonitorPreference.Paused}).Matches(ConversationKind.Direct,direct.TargetId,true),"paused policy blocks recording");
string root=Path.Combine(Path.GetTempPath(),"MonitorTargetsTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);string path=Path.Combine(root,"messages.db");
try{
 var store=new MessageStore(path);var observed=store.ObserveGroup(group.TargetId,group.DisplayName);Check(observed.Preference==MonitorPreference.Closed&&store.Stats().Total==0,"group metadata does not create messages or enable monitoring");
 Check(store.AutoReceiveConfiguredGroups(),"automatic receive preference defaults on without granting any group");store.SaveAutoReceiveConfiguredGroups(false);Check(!new MessageStore(path).AutoReceiveConfiguredGroups(),"explicit auto-receive off persists");store.SaveAutoReceiveConfiguredGroups(true);Check(new MessageStore(path).AutoReceiveConfiguredGroups()&&store.MonitorTargets().All(x=>!x.IsEnabled),"automatic preference does not expand group consent");
 var privateSaved=store.SaveMonitor(direct,null);observed=store.SaveMonitor(observed with{Preference=MonitorPreference.Enabled},observed.Revision);
 Check(store.MonitorTargets().Single(x=>x.Kind==ConversationKind.Direct).Preference==MonitorPreference.Closed,"group toggle leaves private toggle untouched");
 observed=store.SaveMonitor(observed with{LocalAlias="本地群备注"},observed.Revision);observed=store.ObserveGroup(group.TargetId,"改名合成群");Check(observed.IsEnabled&&observed.DisplayName=="改名合成群"&&store.MonitorTargets().Length==2,"directory rename preserves choice and stable group ID");
 Check(observed.Heading=="本地群备注"&&observed.LocalAlias=="本地群备注","directory refresh never overwrites local alias");
 observed=store.SaveMonitor(observed with{Preference=MonitorPreference.Paused},observed.Revision);observed=store.ObserveGroup(group.TargetId,"再次改名");Check(observed.Preference==MonitorPreference.Paused,"refresh never undoes pause");
 bool stale=false;try{store.SaveMonitor(privateSaved with{Preference=MonitorPreference.Enabled},999);}catch(InvalidOperationException){stale=true;}Check(stale,"stale switch rejected");
 stale=false;try{store.SaveMonitor(direct,null);}catch(InvalidOperationException){stale=true;}Check(stale,"duplicate peer ID not silently replaced");
 var reopened=new MessageStore(path);Check(reopened.MonitorTargets().Length==2&&reopened.MonitorTargets().Single(x=>x.Kind==ConversationKind.Group).Preference==MonitorPreference.Paused,"policy persists independently of message data");
 store.DeleteMonitor(privateSaved);Check(store.MonitorTargets().Length==1&&store.Stats().Total==0,"remove policy does not alter message storage");
 Check(store.MonitorTargets().Single().ReceptionStatus.Contains("不采集"),"configured pause never shown as active native receiver");
}finally{string resolved=Path.GetFullPath(root),tempPrefix=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;if(!resolved.StartsWith(tempPrefix,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(resolved).StartsWith("MonitorTargetsTests-",StringComparison.Ordinal))throw new InvalidOperationException("Cleanup target outside the owned test directory.");Directory.Delete(resolved,true);}
Console.WriteLine($"PASS {checks} synthetic group/private target policy and SQLite checks; no live receiving claimed.");
