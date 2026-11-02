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
        var target=previous is null?new MonitorTarget(ConversationKind.Group,room,name,Source:source){NameSource=string.IsNullOrWhiteSpace(name)?null:source}:
            previous with{DisplayName=string.IsNullOrWhiteSpace(name)?previous.DisplayName:name,Source=source,NameSource=string.IsNullOrWhiteSpace(name)?previous.NameSource:source};
        // Refresh never grants monitoring or overwrites pause/closed settings.
        return SaveMonitor(target,previous?.Revision);
    }
    public void DeleteMonitor(MonitorTarget target)
    {
        MonitorTarget.Validate(target);using var connection=Open();using var command=connection.CreateCommand();command.CommandText=MonitorSchema;command.ExecuteNonQuery();
        command.CommandText="DELETE FROM MonitorTargets WHERE Key=$key AND Revision=$revision;";command.Parameters.AddWithValue("$key",target.Key);command.Parameters.AddWithValue("$revision",target.Revision);
        if(command.ExecuteNonQuery()!=1)throw new InvalidOperationException("配置已更新或删除，请刷新。");
    }
    public int ApplyGroupDirectory(IReadOnlyList<DirectoryGroup> groups,DateTimeOffset? observedAt)
    {
        var snapshot=groups.ToArray();
        if(snapshot.Length>512||snapshot.Select(x=>x.RoomId).Distinct(StringComparer.Ordinal).Count()!=snapshot.Length)throw new ArgumentException("目录批次需为最多512个不重复的群ID。");
        if(observedAt<=DateTimeOffset.UnixEpoch)throw new ArgumentException("目录观察时间无效。");
        foreach(var row in snapshot)MonitorTarget.Validate(new(ConversationKind.Group,row.RoomId,row.Name,Source:row.Source));
        using var c=Open();using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;int changed=0;
        foreach(var row in snapshot){
            q.Parameters.Clear();q.CommandText="SELECT Payload FROM MonitorTargets WHERE Key=$key;";q.Parameters.AddWithValue("$key","Group:"+row.RoomId);
            var before=q.ExecuteScalar() is string text?Read<MonitorTarget>(text):null;if(before!=null){MonitorTarget.Validate(before);if(before.Kind!=ConversationKind.Group||before.TargetId!=row.RoomId)throw new InvalidDataException("目录记录与保存的群ID不一致。");}
            bool live=observedAt!=null,hasName=!string.IsNullOrWhiteSpace(row.Name),useName=hasName&&(live||string.IsNullOrWhiteSpace(before?.DisplayName));
            var after=(before??new(ConversationKind.Group,row.RoomId,"",Source:row.Source)) with{
                DisplayName=useName?row.Name:before?.DisplayName??"",
                Source=live?row.Source:before?.Source??"DiagnosticCache",
                NameSource=useName?(live?row.Source:"DiagnosticCache"):before?.NameSource,
                DirectorySeenAt=live?observedAt:before?.DirectorySeenAt,
                NameReadAt=live&&hasName?observedAt:before?.NameReadAt
            };
            if(after==before)continue;
            after=after with{Revision=before is null?0:checked(before.Revision+1)};MonitorTarget.Validate(after);
            q.CommandText=before is null?"INSERT INTO MonitorTargets(Key,Revision,Payload) VALUES($key,$revision,$payload);":"UPDATE MonitorTargets SET Revision=$revision,Payload=$payload WHERE Key=$key AND Revision=$before;";
            q.Parameters.AddWithValue("$revision",after.Revision);q.Parameters.AddWithValue("$payload",Json(after));if(before!=null)q.Parameters.AddWithValue("$before",before.Revision);
            if(q.ExecuteNonQuery()!=1)throw new InvalidOperationException("群配置已改变，整批目录合并已取消。");changed++;
        }
        tx.Commit();return changed;
    }
    public int MergeKnownGroupNames(IReadOnlyDictionary<string,string> names,DateTimeOffset? observedAt=null)
    {
        if(names.Count>512)throw new ArgumentException("单轮群名最多512条。");
        if(observedAt<=DateTimeOffset.UnixEpoch)throw new ArgumentException("群名读取时间无效。");
        foreach(var row in names){MonitorTarget.Validate(new(ConversationKind.Group,row.Key,row.Value));if(string.IsNullOrWhiteSpace(row.Value))throw new ArgumentException("空群名不能覆盖已有资料。");}
        using var connection=Open();using var transaction=connection.BeginTransaction();using var command=connection.CreateCommand();command.Transaction=transaction;int updated=0;
        foreach(var row in names){
            command.Parameters.Clear();command.CommandText="SELECT Payload FROM MonitorTargets WHERE Key=$key;";command.Parameters.AddWithValue("$key","Group:"+row.Key);
            if(command.ExecuteScalar() is not string json)continue;
            var before=Read<MonitorTarget>(json);MonitorTarget.Validate(before);
            if(before.Kind!=ConversationKind.Group||before.TargetId!=row.Key)throw new InvalidDataException("群名资料与已保存群ID不一致。");
            if(before.DisplayName==row.Value&&before.NameSource=="ScopedContactNames"&&(observedAt is null||before.NameReadAt==observedAt))continue;
            var after=before with{DisplayName=row.Value,NameSource="ScopedContactNames",NameReadAt=observedAt??before.NameReadAt,Revision=checked(before.Revision+1)};
            command.CommandText="UPDATE MonitorTargets SET Revision=$revision,Payload=$payload WHERE Key=$key AND Revision=$before;";
            command.Parameters.AddWithValue("$revision",after.Revision);command.Parameters.AddWithValue("$payload",Json(after));command.Parameters.AddWithValue("$before",before.Revision);
            if(command.ExecuteNonQuery()!=1)throw new InvalidOperationException("群配置已改变，本轮群名合并已取消，请刷新。");updated++;
        }
        transaction.Commit();return updated;
    }
}
