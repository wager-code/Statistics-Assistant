namespace MessageAssistant.Storage;
public sealed partial class MessageStore
{
 public bool AutoReceiveConfiguredGroups(){using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT Value FROM Settings WHERE Key='autoReceiveConfiguredGroups';";var value=q.ExecuteScalar();return value is null||value.ToString()=="1";}
 public void SaveAutoReceiveConfiguredGroups(bool enabled){using var c=Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO Settings(Key,Value) VALUES('autoReceiveConfiguredGroups',$value) ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value;";q.Parameters.AddWithValue("$value",enabled?"1":"0");q.ExecuteNonQuery();}
}
