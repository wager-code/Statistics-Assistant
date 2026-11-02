using MessageAssistant.Core;
using Microsoft.Data.Sqlite;

namespace MessageAssistant.Storage;

public sealed partial class MessageStore
{
    public AccountKey? BoundAccount {get;}
    private static (bool HasData,AccountKey? Account) InspectScope(string path)
    {
        if(!File.Exists(path)||new FileInfo(path).Length==0)return(false,null);
        using var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.GetFullPath(path),Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());c.Open();using var q=c.CreateCommand();
        q.CommandText="PRAGMA user_version;";int version=Convert.ToInt32(q.ExecuteScalar());if(version>4)throw new InvalidOperationException("数据库版本高于本程序支持的版本，请使用更新客户端。");
        q.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';";bool data=Convert.ToInt32(q.ExecuteScalar())!=0;
        if(data){
            q.CommandText="SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';";var tables=new HashSet<string>(StringComparer.Ordinal);using(var rows=q.ExecuteReader())while(rows.Read())tables.Add(rows.GetString(0));
            if(!tables.Contains("Messages")||tables.Except(new[]{"Messages","Rules","Memories","Reviews","Settings","NativeReceipts","MonitorTargets","Alerts"},StringComparer.Ordinal).Any())throw new InvalidDataException("目标不是本软件的数据文件，已拒绝访问或覆盖。");
        }
        q.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name='Settings';";
        string? owner=null;if(Convert.ToInt32(q.ExecuteScalar())==1){q.CommandText="SELECT Value FROM Settings WHERE Key='accountWorkspace';";owner=q.ExecuteScalar() as string;}
        if(version==4&&owner is null||version<4&&owner!=null)throw new InvalidDataException("数据库版本与账号归属标记不一致。");
        return(data,owner is null?null:AccountKey.Parse(owner));
    }
}
