using MessageAssistant.Core;

namespace MessageAssistant.Storage;

public sealed partial class MessageStore
{
    private const string ReconciliationPrefix="reconciliation.v1.";
    public IReadOnlyList<ReconciliationSnapshot> Reconciliations()
    {
        using var connection=Open();using var query=connection.CreateCommand();query.CommandText="SELECT Key,Value FROM Settings WHERE Key LIKE 'reconciliation.v1.%';";
        var rows=new List<ReconciliationSnapshot>();using var reader=query.ExecuteReader();while(reader.Read()){
            var item=Read<ReconciliationSnapshot>(reader.GetString(1));item.Validate(BoundAccount?.Value??"unassigned");
            if(reader.GetString(0)!=ReconciliationPrefix+item.Id)throw new InvalidDataException("对账快照索引不一致。");rows.Add(item);
        }
        return rows.OrderByDescending(x=>x.SavedAt).ToArray();
    }
    public (ReconciliationSnapshot Snapshot,bool Existing) SaveReconciliation(OverviewFilter filter)
    {
        var snapshot=ReconciliationSnapshot.Create(GetAuditSnapshot(filter),BoundAccount?.Value??"unassigned");
        var existing=Reconciliations().FirstOrDefault(x=>Json(x.Filter)==Json(filter)&&x.MembershipDigest==snapshot.MembershipDigest&&x.Numbers.SequenceEqual(snapshot.Numbers)&&x.Tails.SequenceEqual(snapshot.Tails));
        if(existing!=null)return(existing,true);
        snapshot.Validate(BoundAccount?.Value??"unassigned");
        using var connection=Open();using var query=connection.CreateCommand();query.CommandText="INSERT INTO Settings(Key,Value) VALUES($key,$value);";
        query.Parameters.AddWithValue("$key",ReconciliationPrefix+snapshot.Id);query.Parameters.AddWithValue("$value",Json(snapshot));query.ExecuteNonQuery();return(snapshot,false);
    }
    public bool ReconciliationMatchesCurrent(ReconciliationSnapshot snapshot)
    {
        snapshot.Validate(BoundAccount?.Value??"unassigned");var current=ReconciliationSnapshot.Create(GetAuditSnapshot(snapshot.Filter),BoundAccount?.Value??"unassigned");
        return snapshot.MembershipDigest==current.MembershipDigest&&snapshot.Numbers.SequenceEqual(current.Numbers)&&snapshot.Tails.SequenceEqual(current.Tails);
    }
    public void DeleteReconciliation(string id,string expectedDigest)
    {
        var item=Reconciliations().SingleOrDefault(x=>x.Id==id)??throw new InvalidOperationException("快照已删除，请刷新。");
        if(item.Digest!=expectedDigest)throw new InvalidOperationException("快照已改变，删除未执行。");
        using var connection=Open();using var query=connection.CreateCommand();query.CommandText="DELETE FROM Settings WHERE Key=$key AND Value=$value;";query.Parameters.AddWithValue("$key",ReconciliationPrefix+id);query.Parameters.AddWithValue("$value",Json(item));
        if(query.ExecuteNonQuery()!=1)throw new InvalidOperationException("快照已改变或不存在，请刷新。");
    }
}
