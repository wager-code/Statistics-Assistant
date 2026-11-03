namespace MessageAssistant.Storage;
public sealed partial class MessageStore
{
 public string[] ManualGroups(){using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT DISTINCT GroupName FROM Messages ORDER BY GroupName;";using var r=q.ExecuteReader();var names=new List<string>();while(r.Read())names.Add(r.GetString(0));return names.ToArray();}
 public bool HasManualText(string group,string raw){using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT EXISTS(SELECT 1 FROM Messages WHERE GroupName=$g AND Body=$b AND Origin='ManualInput');";q.Parameters.AddWithValue("$g",group);q.Parameters.AddWithValue("$b",raw);return (long)q.ExecuteScalar()! !=0;}
}
