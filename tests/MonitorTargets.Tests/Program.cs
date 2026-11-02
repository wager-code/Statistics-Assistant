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
// Filtering is a read-only view; names never become monitor identities.
var listFixture=new[]{
 new MonitorTarget(ConversationKind.Group,"list_one@chatroom","同名工作群",MonitorPreference.Enabled){LocalAlias="工作甲"},
 new MonitorTarget(ConversationKind.Group,"list_two@chatroom","同名工作群"),
 new MonitorTarget(ConversationKind.Group,"list_paused@chatroom","暂停工作群",MonitorPreference.Paused),
 new MonitorTarget(ConversationKind.Direct,"wxid_list_one","同名联系人",MonitorPreference.Enabled){LocalAlias="客户甲"},
 new MonitorTarget(ConversationKind.Direct,"wxid_list_two","同名联系人"),
 new MonitorTarget(ConversationKind.Direct,"wxid_list_paused","暂停联系人",MonitorPreference.Paused)};
var beforeFilter=listFixture.ToArray();
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Group,null).Length==3,"group list excludes private peers");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Direct,"").Length==3,"private list excludes groups");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Group,"",MonitorListState.Enabled).Single().TargetId=="list_one@chatroom","only enabled groups selected");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Group,"",MonitorListState.Disabled).Length==2,"closed and paused groups are not enabled");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Direct,"",MonitorListState.Disabled).Length==2,"closed and paused private peers are not enabled");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Group,"同名工作群").Length==2,"same group name retains separate IDs");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Direct,"同名联系人").Length==2,"same contact name retains separate IDs");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Group," 工作甲 ").Single().TargetId=="list_one@chatroom","group local alias search trims whitespace");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Direct,"客户甲").Single().TargetId=="wxid_list_one","private local alias searchable");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Direct," WXID_LIST_ONE ").Single().TargetId=="wxid_list_one","user ID search is case insensitive");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Group,"LIST_ONE@CHATROOM",MonitorListState.Disabled).Length==0,"name query and state filter are intersected");
Check(MonitorTargetList.Filter(listFixture,ConversationKind.Direct,"no such fixture").Length==0,"no matching contact returns an empty view");
Check(listFixture.SequenceEqual(beforeFilter),"filtering never changes grants revisions or names");
bool invalidFilter=false;try{MonitorTargetList.Filter(listFixture,ConversationKind.Group,"",(MonitorListState)99);}catch(ArgumentException){invalidFilter=true;}Check(invalidFilter,"invalid UI filter rejected");
string root=Path.Combine(Path.GetTempPath(),"MonitorTargetsTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);string path=Path.Combine(root,"messages.db");
try{
 var store=new MessageStore(path);var observed=store.ObserveGroup(group.TargetId,group.DisplayName);Check(observed.Preference==MonitorPreference.Closed&&store.Stats().Total==0,"group metadata does not create messages or enable monitoring");
 Check(store.AutoReceiveConfiguredGroups(),"automatic receive preference defaults on without granting any group");store.SaveAutoReceiveConfiguredGroups(false);Check(!new MessageStore(path).AutoReceiveConfiguredGroups(),"explicit auto-receive off persists");store.SaveAutoReceiveConfiguredGroups(true);Check(new MessageStore(path).AutoReceiveConfiguredGroups()&&store.MonitorTargets().All(x=>!x.IsEnabled),"automatic preference does not expand group consent");
 var privateSaved=store.SaveMonitor(direct,null);observed=store.SaveMonitor(observed with{Preference=MonitorPreference.Enabled},observed.Revision);
 Check(store.MonitorTargets().Single(x=>x.Kind==ConversationKind.Direct).Preference==MonitorPreference.Closed,"group toggle leaves private toggle untouched");
 observed=store.SaveMonitor(observed with{LocalAlias="本地群备注"},observed.Revision);observed=store.ObserveGroup(group.TargetId,"改名合成群");Check(observed.IsEnabled&&observed.DisplayName=="改名合成群"&&store.MonitorTargets().Length==2,"directory rename preserves choice and stable group ID");
 Check(observed.Heading=="本地群备注"&&observed.LocalAlias=="本地群备注","directory refresh never overwrites local alias");
 var queryNames=new Dictionary<string,string>{{group.TargetId,"查询合成群名"},{"unknown@chatroom","不应创建的群"}};
 Check(store.MergeKnownGroupNames(queryNames)==1,"scoped names merge only existing IDs");var renamed=store.MonitorTargets().Single(x=>x.Kind==ConversationKind.Group);
 Check(renamed.DisplayName=="查询合成群名"&&renamed.NameSource=="ScopedContactNames"&&renamed.IsEnabled&&renamed.LocalAlias=="本地群备注","name merge preserves toggle and alias with provenance");
 Check(store.MergeKnownGroupNames(queryNames)==0,"identical name snapshot does not bump revision");
 renamed=store.ObserveGroup(group.TargetId,"","LoginSessionIds");Check(renamed.DisplayName=="查询合成群名"&&renamed.NameSource=="ScopedContactNames","ID-only refresh does not erase learned names");
 bool rejectedNames=false;try{store.MergeKnownGroupNames(new Dictionary<string,string>{{group.TargetId,"不应部分保存"},{"wxid_friend","禁止好友资料"}});}catch(ArgumentException){rejectedNames=true;}Check(rejectedNames&&store.MonitorTargets().Single(x=>x.Kind==ConversationKind.Group).DisplayName=="查询合成群名","invalid batch does not partly update or admit friends");
 observed=renamed;
 observed=store.SaveMonitor(observed with{Preference=MonitorPreference.Paused},observed.Revision);observed=store.ObserveGroup(group.TargetId,"再次改名");Check(observed.Preference==MonitorPreference.Paused,"refresh never undoes pause");
 bool stale=false;try{store.SaveMonitor(privateSaved with{Preference=MonitorPreference.Enabled},999);}catch(InvalidOperationException){stale=true;}Check(stale,"stale switch rejected");
 stale=false;try{store.SaveMonitor(direct,null);}catch(InvalidOperationException){stale=true;}Check(stale,"duplicate peer ID not silently replaced");
 var reopened=new MessageStore(path);Check(reopened.MonitorTargets().Length==2&&reopened.MonitorTargets().Single(x=>x.Kind==ConversationKind.Group).Preference==MonitorPreference.Paused,"policy persists independently of message data");
 store.DeleteMonitor(privateSaved);Check(store.MonitorTargets().Length==1&&store.Stats().Total==0,"remove policy does not alter message storage");
 Check(store.MonitorTargets().Single().ReceptionStatus.Contains("不采集"),"configured pause never shown as active native receiver");
 var seenAt=DateTimeOffset.FromUnixTimeSeconds(2000);
 var batch=new[]{new DirectoryGroup(group.TargetId,"本轮群名","LoginSessionIds"),new DirectoryGroup("new_batch@chatroom","","LoginSessionIds")};
 Check(store.ApplyGroupDirectory(batch,seenAt)==2,"validated directory batch commits together");
 var current=store.MonitorTargets().Single(x=>x.TargetId==group.TargetId);var newGroup=store.MonitorTargets().Single(x=>x.TargetId=="new_batch@chatroom");
 Check(current.Preference==MonitorPreference.Paused&&current.LocalAlias=="本地群备注"&&current.DirectorySeenAt==seenAt&&current.NameReadAt==seenAt,"fresh observation preserves choice/alias and timestamps provenance");
 Check(!newGroup.IsEnabled&&newGroup.NameReadAt==null&&newGroup.DirectorySeenAt==seenAt,"new ID remains closed and does not invent name evidence");
 Check(store.ApplyGroupDirectory(batch,seenAt)==0,"identical directory observation is idempotent");
 store.ApplyGroupDirectory([new(group.TargetId,"过期缓存名","DiagnosticCache")],null);
 Check(store.MonitorTargets().Single(x=>x.TargetId==group.TargetId)==current,"cache does not replace live name or refresh its timestamps");
 Check(store.ApplyGroupDirectory([],seenAt)==0&&store.MonitorTargets().Length==2,"empty observation never deletes saved groups");
 bool batchRejected=false;try{store.ApplyGroupDirectory([new("must_not_exist@chatroom","One"),new("wxid_friend","Forbidden")],seenAt);}catch(ArgumentException){batchRejected=true;}Check(batchRejected&&store.MonitorTargets().Length==2,"invalid batch cannot partly add a group");
 using(var inject=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+path+";Pooling=False")){
  inject.Open();using var q=inject.CreateCommand();q.CommandText="INSERT INTO MonitorTargets(Key,Revision,Payload) VALUES('Group:corrupt@chatroom',0,$payload);";
  q.Parameters.AddWithValue("$payload",System.Text.Json.JsonSerializer.Serialize(new MonitorTarget(ConversationKind.Group,"different@chatroom","Synthetic corrupt fixture"),AssistantJson.Options));q.ExecuteNonQuery();
  bool rolledBack=false;try{store.ApplyGroupDirectory([new("atomic_new@chatroom","First"),new("corrupt@chatroom","Second")],seenAt);}catch(InvalidDataException){rolledBack=true;}
  q.CommandText="SELECT count(*) FROM MonitorTargets WHERE Key='Group:atomic_new@chatroom';";Check(rolledBack&&Convert.ToInt32(q.ExecuteScalar())==0,"transaction rolls back earlier writes if existing metadata conflicts");
  q.CommandText="DELETE FROM MonitorTargets WHERE Key='Group:corrupt@chatroom';";q.ExecuteNonQuery();
 }
 store.MergeKnownGroupNames(new Dictionary<string,string>{{group.TargetId,"限定查询名称"}},seenAt.AddSeconds(1));var named=store.MonitorTargets().Single(x=>x.TargetId==group.TargetId);
 Check(named.NameReadAt==seenAt.AddSeconds(1)&&named.DirectorySeenAt==seenAt&&named.Preference==MonitorPreference.Paused,"scoped name time independent of directory observation time");
 Check(GroupDirectoryPresentation.Describe(named,false,true).Contains("已保存缓存")&&GroupDirectoryPresentation.Describe(named,false,true).Contains("名称本轮取得"),"fresh name does not pretend cached ID came from this round");
 Check(GroupDirectoryPresentation.Describe(newGroup,false,false).Contains("群名未取得")&&GroupDirectoryPresentation.Describe(named,false,false).Contains("上次取得"),"unknown and cached name states are explicit");
}finally{string resolved=Path.GetFullPath(root),tempPrefix=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;if(!resolved.StartsWith(tempPrefix,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(resolved).StartsWith("MonitorTargetsTests-",StringComparison.Ordinal))throw new InvalidOperationException("Cleanup target outside the owned test directory.");Directory.Delete(resolved,true);}
Console.WriteLine($"PASS {checks} synthetic group/private target policy and SQLite checks; no live receiving claimed.");
