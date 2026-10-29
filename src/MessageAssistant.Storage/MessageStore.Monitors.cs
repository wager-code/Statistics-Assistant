using MessageAssistant.Core;

namespace MessageAssistant.Storage;
public sealed partial class MessageStore
{
    private const string MonitorSchema="CREATE TABLE IF NOT EXISTS MonitorTargets (Key TEXT PRIMARY KEY,Revision INTEGER NOT NULL,Payload TEXT NOT NULL);";
    public MonitorTarget[] MonitorTargets()
    {
        using var connection=Open();using var command=connection.CreateCommand();command.CommandText=MonitorSchema;command.ExecuteNonQuery();
        command.CommandText="SELECT Payload FROM MonitorTargets ORDER BY Key;";using var reader=command.ExecuteReader();var result=new List<MonitorTarget>();
        while(reader.Read()){var target=Read<MonitorTarget>(reader.GetString(0));MonitorTarget.Validate(target);result.Add(target);}return result.ToArray();
    }
    public MonitorTarget SaveMonitor(MonitorTarget target,int? expectedRevision)
    {
        MonitorTarget.Validate(target);using var connection=Open();using var schema=connection.CreateCommand();schema.CommandText=MonitorSchema;schema.ExecuteNonQuery();
        using var transaction=connection.BeginTransaction();using var command=connection.CreateCommand();command.Transaction=transaction;
        command.CommandText="SELECT Revision FROM MonitorTargets WHERE Key=$key;";command.Parameters.AddWithValue("$key",target.Key);var existing=command.ExecuteScalar();
        if((existing is null&&expectedRevision is not null)||(existing is not null&&(expectedRevision is null||Convert.ToInt32(existing)!=expectedRevision)))throw new InvalidOperationException("配置已被更新，请刷新后重试。");
        var after=target with{Revision=existing is null?0:checked(Convert.ToInt32(existing)+1)};
        command.CommandText="INSERT INTO MonitorTargets(Key,Revision,Payload) VALUES($key,$revision,$payload) ON CONFLICT(Key) DO UPDATE SET Revision=excluded.Revision,Payload=excluded.Payload;";
        command.Parameters.AddWithValue("$revision",after.Revision);command.Parameters.AddWithValue("$payload",Json(after));command.ExecuteNonQuery();transaction.Commit();return after;
    }
    public MonitorTarget ObserveGroup(string room,string name,string source="ClientContactObservation")
    {
        var previous=MonitorTargets().SingleOrDefault(x=>x.Kind==ConversationKind.Group&&x.TargetId==room);
        var target=previous is null?new MonitorTarget(ConversationKind.Group,room,name,Source:source):
            previous with{DisplayName=string.IsNullOrWhiteSpace(name)?previous.DisplayName:name,Source=source};
        // Refresh never grants monitoring or overwrites pause/closed settings.
        return SaveMonitor(target,previous?.Revision);
    }
    public void DeleteMonitor(MonitorTarget target)
    {
        MonitorTarget.Validate(target);using var connection=Open();using var command=connection.CreateCommand();command.CommandText=MonitorSchema;command.ExecuteNonQuery();
        command.CommandText="DELETE FROM MonitorTargets WHERE Key=$key AND Revision=$revision;";command.Parameters.AddWithValue("$key",target.Key);command.Parameters.AddWithValue("$revision",target.Revision);
        if(command.ExecuteNonQuery()!=1)throw new InvalidOperationException("配置已更新或删除，请刷新。");
    }
}
