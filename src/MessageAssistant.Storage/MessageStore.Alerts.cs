using MessageAssistant.Core;
using Microsoft.Data.Sqlite;
namespace MessageAssistant.Storage;

public sealed partial class MessageStore : IAlertData
{
    private const string AlertSchema="CREATE TABLE IF NOT EXISTS Alerts (Id TEXT PRIMARY KEY, MessageId TEXT NOT NULL UNIQUE REFERENCES Messages(Id) ON DELETE CASCADE, At TEXT NOT NULL, Delivery TEXT NOT NULL, Payload TEXT NOT NULL);CREATE INDEX IF NOT EXISTS IX_Alerts_At ON Alerts(At);";
    public AlertSettings AlertSettings(){using var c=Open();return ReadAlertSettings(c,null);}
    private static AlertSettings ReadAlertSettings(SqliteConnection c,SqliteTransaction? tx){using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT Value FROM Settings WHERE Key='alerts';";var result=q.ExecuteScalar() is string json?Read<AlertSettings>(json):new();result.Validate();return result;}
    public void SaveAlertSettings(AlertSettings settings){settings.Validate();using var c=Open();using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="INSERT INTO Settings(Key,Value) VALUES('alerts',$json) ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value;";q.Parameters.AddWithValue("$json",Json(settings));q.ExecuteNonQuery();tx.Commit();if(!settings.Enabled)SuppressPendingAlerts(AlertDelivery.Disabled);}
    private static void QueueAlert(SqliteConnection c,SqliteTransaction tx,MessageRecord message,DateTimeOffset now)
    {
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT Payload FROM Rules;";var rules=new List<KeywordRule>();using(var r=q.ExecuteReader())while(r.Read())rules.Add(Read<KeywordRule>(r.GetString(0)));
        var alert=AlertPolicy.Create(message,rules,ReadAlertSettings(c,tx),now);if(alert is null)return;
        q.CommandText="INSERT INTO Alerts(Id,MessageId,At,Delivery,Payload) VALUES($id,$message,$at,$delivery,$payload);";q.Parameters.AddWithValue("$id",alert.Id);q.Parameters.AddWithValue("$message",alert.MessageId);q.Parameters.AddWithValue("$at",alert.At.ToUniversalTime().ToString("O"));q.Parameters.AddWithValue("$delivery",alert.Delivery.ToString());q.Parameters.AddWithValue("$payload",Json(alert));q.ExecuteNonQuery();
    }
    public IReadOnlyList<AlertRecord> Alerts(int limit=200){if(limit is <1 or >1000)throw new ArgumentException("提醒列表上限需为1–1000。");using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT Payload FROM Alerts ORDER BY At DESC,Id DESC LIMIT $limit;";q.Parameters.AddWithValue("$limit",limit);using var r=q.ExecuteReader();var rows=new List<AlertRecord>();while(r.Read())rows.Add(Read<AlertRecord>(r.GetString(0)));return rows;}
    public AlertRecord? ClaimAlert(DateTimeOffset since,DateTimeOffset now)
    {
        using var c=Open();using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="SELECT A.Payload,M.Payload FROM Alerts A JOIN Messages M ON M.Id=A.MessageId WHERE A.Delivery='Pending' ORDER BY A.At,A.Id LIMIT 1;";
        AlertRecord row;MessageRecord message;using(var r=q.ExecuteReader()){if(!r.Read())return null;row=Read<AlertRecord>(r.GetString(0));message=Read<MessageRecord>(r.GetString(1));}
        var settings=ReadAlertSettings(c,tx);var result=row.At<since||now-row.At>TimeSpan.FromMinutes(2)||message.ExcludedFromReports?AlertDelivery.Expired:!settings.Enabled?AlertDelivery.Disabled:settings.IsQuiet(now.ToLocalTime())?AlertDelivery.Quiet:AlertDelivery.Sending;
        row=row with{Delivery=result};q.CommandText="UPDATE Alerts SET Delivery=$state,Payload=$payload WHERE Id=$id AND Delivery='Pending';";q.Parameters.AddWithValue("$state",result.ToString());q.Parameters.AddWithValue("$payload",Json(row));q.Parameters.AddWithValue("$id",row.Id);if(q.ExecuteNonQuery()!=1)throw new InvalidOperationException("提醒状态已改变。");tx.Commit();return row;
    }
    public void FinishAlert(string id,AlertDelivery result,string? error=null)
    {
        if(result is not (AlertDelivery.Submitted or AlertDelivery.Failed or AlertDelivery.Uncertain or AlertDelivery.Expired))throw new ArgumentException("提醒结束状态无效。");
        using var c=Open();using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT Payload FROM Alerts WHERE Id=$id AND Delivery='Sending';";q.Parameters.AddWithValue("$id",id);if(q.ExecuteScalar() is not string text)return;
        var row=Read<AlertRecord>(text) with{Delivery=result,ErrorCode=error};q.CommandText="UPDATE Alerts SET Delivery=$state,Payload=$payload WHERE Id=$id AND Delivery='Sending';";q.Parameters.AddWithValue("$state",result.ToString());q.Parameters.AddWithValue("$payload",Json(row));q.ExecuteNonQuery();tx.Commit();
    }
    public void SuppressPendingAlerts(AlertDelivery reason)
    {
        if(reason is not (AlertDelivery.Expired or AlertDelivery.Disabled))throw new ArgumentException("提醒暂停原因无效。");
        using var c=Open();using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT Payload FROM Alerts WHERE Delivery IN ('Pending','Sending');";var rows=new List<AlertRecord>();using(var r=q.ExecuteReader())while(r.Read())rows.Add(Read<AlertRecord>(r.GetString(0)));
        foreach(var old in rows){var row=old with{Delivery=old.Delivery==AlertDelivery.Sending?AlertDelivery.Uncertain:reason};q.Parameters.Clear();q.CommandText="UPDATE Alerts SET Delivery=$state,Payload=$payload WHERE Id=$id;";q.Parameters.AddWithValue("$state",row.Delivery.ToString());q.Parameters.AddWithValue("$payload",Json(row));q.Parameters.AddWithValue("$id",row.Id);q.ExecuteNonQuery();}tx.Commit();
    }
    public void ClearAlertHistory(){using var c=Open();using var q=c.CreateCommand();q.CommandText="DELETE FROM Alerts WHERE Delivery NOT IN ('Pending','Sending');";q.ExecuteNonQuery();}
}
