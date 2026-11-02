using Microsoft.Data.Sqlite;
namespace MessageAssistant.Storage;
public sealed partial class MessageStore
{
 public long InspectBackup(string path)
 {
  path=Path.GetFullPath(path);if(!File.Exists(path)||new FileInfo(path).Length>256L*1024*1024)throw new ArgumentException("请选择不超过256MB的本软件备份。");
  using var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());c.Open();using var tx=c.BeginTransaction(deferred:true);ValidateBackup(c,BoundAccount,tx);using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT COUNT(*) FROM Messages;";var count=Convert.ToInt64(q.ExecuteScalar());tx.Commit();return count;
 }
}
