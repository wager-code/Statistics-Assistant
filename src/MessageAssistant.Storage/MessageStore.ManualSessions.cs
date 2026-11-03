using MessageAssistant.Core;
using Microsoft.Data.Sqlite;
namespace MessageAssistant.Storage;

public sealed record ManualSession(string Id,string Name,string? LegacyGroup=null)
{
 [System.Text.Json.Serialization.JsonIgnore]public string Scope=>ConversationFilter.Session(Id,LegacyGroup);
}
public sealed partial class MessageStore
{
 private const string SessionCatalogKey="manualSessions.v1";
 public ManualSession[] ManualSessions()
 {
  using var c=Open();using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;
  q.CommandText="SELECT Value FROM Settings WHERE Key=$k";q.Parameters.AddWithValue("$k",SessionCatalogKey);
  var sessions=(q.ExecuteScalar() is string raw?Read<ManualSession[]>(raw):[]).ToList();
  q.Parameters.Clear();q.CommandText="SELECT DISTINCT GroupName FROM Messages WHERE json_extract(Payload,'$.ManualSessionId') IS NULL ORDER BY GroupName";
  var groups=new List<string>();using(var r=q.ExecuteReader())while(r.Read())groups.Add(r.GetString(0));
  bool added=false;foreach(string group in groups)
   if(!sessions.Any(x=>x.LegacyGroup==group)){string name=group;int suffix=2;while(sessions.Any(x=>string.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase)))name=group+" ("+(suffix++)+")";sessions.Add(new(Guid.NewGuid().ToString("N"),name,group));added=true;}
  if(added)WriteSessions(q,sessions.ToArray());tx.Commit();return sessions.ToArray();
 }
 private static void WriteSessions(SqliteCommand q,ManualSession[] sessions){q.Parameters.Clear();q.CommandText="INSERT INTO Settings(Key,Value) VALUES($k,$v) ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value";q.Parameters.AddWithValue("$k",SessionCatalogKey);q.Parameters.AddWithValue("$v",Json(sessions));q.ExecuteNonQuery();}
 public ManualSession SaveManualSession(string? id,string name,string? expectedName=null)
 {
  name=name.Trim();if(name.Length is <1 or >80||name.Any(char.IsControl))throw new ArgumentException("会话名称需为1—80字，不能含换行或控制字符。");
  ManualSessions();using var c=Open();using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT Value FROM Settings WHERE Key=$k";q.Parameters.AddWithValue("$k",SessionCatalogKey);
  var sessions=(q.ExecuteScalar() is string raw?Read<ManualSession[]>(raw):[]).ToList();
  if(sessions.Any(x=>x.Id!=id&&string.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("已有同名会话，请换一个名称。");
  ManualSession next;
  if(id is null){next=new(Guid.NewGuid().ToString("N"),name);sessions.Add(next);}
  else{int index=sessions.FindIndex(x=>x.Id==id);if(index<0||sessions[index].Name!=expectedName)throw new InvalidOperationException("会话已变化，请刷新后重试。");next=sessions[index] with{Name=name};sessions[index]=next;}
  WriteSessions(q,sessions.ToArray());tx.Commit();return next;
 }
 public string? ActiveManualSession(){using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT Value FROM Settings WHERE Key='manualSession.active'";return q.ExecuteScalar() as string;}
 public void SaveActiveManualSession(string id){if(!ManualSessions().Any(x=>x.Id==id))throw new ArgumentException("会话不存在。");using var c=Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO Settings(Key,Value) VALUES('manualSession.active',$id) ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value";q.Parameters.AddWithValue("$id",id);q.ExecuteNonQuery();}
}
