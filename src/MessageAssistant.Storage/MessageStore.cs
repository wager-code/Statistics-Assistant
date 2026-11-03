using System.Text.Json;
using MessageAssistant.Core;
using Microsoft.Data.Sqlite;

namespace MessageAssistant.Storage;

public sealed partial class MessageStore : IGroupDirectoryData
{
    public string DatabasePath { get; }
    public MessageStore(string databasePath,AccountKey? account=null)
    {
        DatabasePath = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        var prior=InspectScope(DatabasePath);
        if(account!=null&&prior.HasData&&prior.Account!=account)throw new InvalidOperationException("数据库归属与当前账号不一致；旧的未绑定数据不能自动认领。");
        BoundAccount=account??prior.Account;
        Initialize();
    }
    private SqliteConnection Open(bool initializing=false)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = DatabasePath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false, DefaultTimeout = 5 }.ToString());
        connection.Open();
        if(!initializing&&BoundAccount!=null){try{using var scope=connection.CreateCommand();scope.CommandText="SELECT Value FROM Settings WHERE Key='accountWorkspace' AND (SELECT user_version FROM pragma_user_version)=4;";if(scope.ExecuteScalar()?.ToString()!=BoundAccount.Value)throw new InvalidOperationException("数据库账号归属发生变化，已拒绝访问。");}catch{connection.Dispose();throw;}}
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys=ON; PRAGMA secure_delete=ON;";
        command.ExecuteNonQuery();
        return connection;
    }
    private static string Json<T>(T value) => JsonSerializer.Serialize(value, AssistantJson.Options);
    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, AssistantJson.Options) ?? throw new InvalidDataException("本地记录格式不完整。");
    private void Initialize()
    {
        using var connection = Open(initializing:true);
        using var check = connection.CreateCommand(); check.CommandText = "PRAGMA user_version;";
        int version=Convert.ToInt32(check.ExecuteScalar());
        if(version>4)throw new InvalidOperationException("数据库版本高于本程序支持的版本，请使用更新客户端。");
        if(version==1){string backup=DatabasePath+".pre-native-v1-"+Guid.NewGuid().ToString("N")+".db";using var destination=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=backup,Pooling=false}.ToString());destination.Open();connection.BackupDatabase(destination);}
        if(version==2){string backup=DatabasePath+".pre-audit-v2-"+Guid.NewGuid().ToString("N")+".db";using var destination=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=backup,Pooling=false}.ToString());destination.Open();connection.BackupDatabase(destination);}
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Messages (
              Id TEXT PRIMARY KEY, Fingerprint TEXT NOT NULL UNIQUE, GroupName TEXT NOT NULL,
              Body TEXT NOT NULL, Category TEXT NULL, ReviewStatus TEXT NOT NULL, Origin TEXT NOT NULL,
              CreatedAt TEXT NOT NULL, Revision INTEGER NOT NULL, Payload TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS IX_Messages_CreatedAt ON Messages(CreatedAt);
            CREATE TABLE IF NOT EXISTS Rules (Id TEXT PRIMARY KEY, Payload TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS Memories (Fingerprint TEXT PRIMARY KEY, SourceMessageId TEXT NOT NULL REFERENCES Messages(Id) ON DELETE CASCADE, Payload TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS Reviews (Id TEXT PRIMARY KEY, MessageId TEXT NOT NULL REFERENCES Messages(Id) ON DELETE CASCADE, At TEXT NOT NULL, Payload TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS Settings (Key TEXT PRIMARY KEY, Value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS NativeReceipts (Identity TEXT PRIMARY KEY,RecordId TEXT NOT NULL);
            """;
        command.ExecuteNonQuery();
        command.CommandText = MonitorSchema;
        command.ExecuteNonQuery();
        command.CommandText=AlertSchema;command.ExecuteNonQuery();
        if(BoundAccount!=null){
            command.CommandText="INSERT INTO Settings(Key,Value) VALUES('accountWorkspace',$account) ON CONFLICT(Key) DO NOTHING;";command.Parameters.AddWithValue("$account",BoundAccount.Value);command.ExecuteNonQuery();command.Parameters.Clear();
            command.CommandText="SELECT Value FROM Settings WHERE Key='accountWorkspace';";if(command.ExecuteScalar()?.ToString()!=BoundAccount.Value)throw new InvalidOperationException("数据库账号归属冲突。");
        }
        command.CommandText=BoundAccount is null?"PRAGMA user_version=3;":"PRAGMA user_version=4;";command.ExecuteNonQuery();
        command.CommandText = "SELECT COUNT(*) FROM Settings WHERE Key='rulesInitialized';";
        if (Convert.ToInt64(command.ExecuteScalar()) == 0)
        {
            foreach (var rule in new[]
            {
                new KeywordRule("demo-meeting", "示例：会议通知", "会议通知", ["开会", "会议"]),
                new KeywordRule("demo-task", "示例：待办事项", "待办事项", ["待办", "请完成"]),
                new KeywordRule("demo-file", "示例：文件资料", "文件资料", ["附件", "文档"])
            }) WriteRule(connection, transaction, rule);
            command.CommandText = "INSERT INTO Settings(Key,Value) VALUES('rulesInitialized','1');";
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public MessageRecord? Find(string id)
    {
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT Payload FROM Messages WHERE Id=$id;"; command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() is string json ? Read<MessageRecord>(json) : null;
    }
    public MessageRecord? FindFingerprint(string fingerprint)
    {
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT Payload FROM Messages WHERE Fingerprint=$hash;"; command.Parameters.AddWithValue("$hash", fingerprint);
        return command.ExecuteScalar() is string json ? Read<MessageRecord>(json) : null;
    }
    public SubmitResult Add(MessageRecord message)
        => AddBatch([message])[0];
    public IReadOnlyList<SubmitResult> AddBatch(IReadOnlyList<MessageRecord> messages)
    {
        if(messages.Any(x=>x.Origin is MessageOrigin.WeChatGroup or MessageOrigin.WeChatPrivate||x.NativeIdentity!=null))throw new InvalidOperationException("微信记录必须经过会话授权与稳定ID事务入口。");
        if(messages.Any(x=>x.ExcludedFromReports))throw new InvalidOperationException("新记录不能绕过审计直接设置报告排除状态。");
        using var connection = Open(); using var transaction = connection.BeginTransaction();
        var results = new List<SubmitResult>();
        foreach (var message in messages)
        {
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = """
            INSERT INTO Messages(Id,Fingerprint,GroupName,Body,Category,ReviewStatus,Origin,CreatedAt,Revision,Payload)
            VALUES($id,$hash,$group,$body,$category,$review,$origin,$at,$revision,$payload)
            ON CONFLICT(Fingerprint) DO NOTHING;
            """;
            BindMessage(command, message);
            if (command.ExecuteNonQuery() == 1) results.Add(new(message, false));
            else
            {
                command.Parameters.Clear(); command.CommandText = "SELECT Payload FROM Messages WHERE Fingerprint=$hash;";
                command.Parameters.AddWithValue("$hash", message.Fingerprint);
                results.Add(new(Read<MessageRecord>((string)(command.ExecuteScalar() ?? throw new InvalidOperationException("重复记录读取失败。"))), true));
            }
        }
        transaction.Commit(); return results;
    }
    private static void BindMessage(SqliteCommand command, MessageRecord message)
    {
        command.Parameters.AddWithValue("$id", message.Id); command.Parameters.AddWithValue("$hash", message.Fingerprint);
        command.Parameters.AddWithValue("$group", message.GroupName); command.Parameters.AddWithValue("$body", message.RawText);
        command.Parameters.AddWithValue("$category", (object?)message.Current.Category ?? DBNull.Value);
        command.Parameters.AddWithValue("$review", message.ReviewStatus.ToString()); command.Parameters.AddWithValue("$origin", message.Origin.ToString());
        command.Parameters.AddWithValue("$at", message.CreatedAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$revision", message.Revision); command.Parameters.AddWithValue("$payload", Json(message));
    }
    public IReadOnlyList<MessageRecord> Query(bool? recognized = null, string query = "", string group = "", int limit = 500, TimeWindow? window = null, bool includeSynthetic = true, bool pendingOnly = false)
    {
        window?.Validate();
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT Payload FROM Messages WHERE
             ($kind=-1 OR ($kind=1 AND Category IS NOT NULL) OR ($kind=0 AND Category IS NULL))
             AND ($q='' OR instr(lower(Body),lower($q))>0 OR instr(lower(coalesce(Category,'')),lower($q))>0)
             AND ($group='' OR (substr($group,1,11)='group-name:' AND GroupName=substr($group,12)) OR (substr($group,1,11)<>'group-name:' AND (instr(lower(GroupName),lower($group))>0 OR json_extract(Messages.Payload,'$.NativeIdentity.RoomId')=$group)))
             AND {TimeFilterSql}
             AND ($pendingOnly=0 OR (ReviewStatus='Unreviewed' AND Category IS NOT NULL))
             ORDER BY CreatedAt DESC,Id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$kind", recognized is null ? -1 : recognized.Value ? 1 : 0);
        command.Parameters.AddWithValue("$q", query); command.Parameters.AddWithValue("$group", group); command.Parameters.AddWithValue("$limit", limit);
        BindTime(command, window, includeSynthetic);
        command.Parameters.AddWithValue("$pendingOnly", pendingOnly ? 1 : 0);
        using var reader = command.ExecuteReader(); var results = new List<MessageRecord>();
        while (reader.Read()) results.Add(Read<MessageRecord>(reader.GetString(0)));
        return results;
    }
    public MessageStats Stats(TimeWindow? window = null, bool includeSynthetic = true, string group = "", string query = "")
    {
        window?.Validate();
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*),coalesce(SUM(Category IS NOT NULL),0),coalesce(SUM(Category IS NULL),0),coalesce(SUM(ReviewStatus='Unreviewed' AND Category IS NOT NULL),0) FROM Messages WHERE {TimeFilterSql} AND {TextFilterSql};";
        BindTime(command, window, includeSynthetic);
        command.Parameters.AddWithValue("$group", group); command.Parameters.AddWithValue("$q", query);
        using var reader = command.ExecuteReader(); reader.Read();
        return new(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3));
    }
    public IReadOnlyList<KeywordRule> Rules()
    {
        using var connection = Open(); using var command = connection.CreateCommand(); command.CommandText = "SELECT Payload FROM Rules ORDER BY Id;";
        using var reader = command.ExecuteReader(); var result = new List<KeywordRule>();
        while (reader.Read()) result.Add(Read<KeywordRule>(reader.GetString(0))); return result;
    }
    public IReadOnlyList<HumanMemory> Memories()
    {
        using var connection = Open(); using var command = connection.CreateCommand(); command.CommandText = "SELECT Memories.Payload FROM Memories JOIN Messages ON Messages.Id=Memories.SourceMessageId WHERE coalesce(json_extract(Messages.Payload,'$.ExcludedFromReports'),0)=0;";
        using var reader = command.ExecuteReader(); var result = new List<HumanMemory>();
        while (reader.Read()) result.Add(Read<HumanMemory>(reader.GetString(0))); return result;
    }
    public void SaveRule(KeywordRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Id)||rule.Id.Length>100||string.IsNullOrWhiteSpace(rule.Name)||rule.Name.Length>100||rule.GroupScope?.Length>255 || string.IsNullOrWhiteSpace(rule.Category) || rule.Category.Length > 80
            || rule.Keywords.Length is 0 or > 30 || rule.Keywords.Any(k => string.IsNullOrWhiteSpace(k) || k.Length > 100))
            throw new ArgumentException("请填写规则名称、80 字以内的类别及 1–30 个非空关键词（单个不超过 100 字）。");
        using var connection = Open(); using var transaction = connection.BeginTransaction();
        WriteRule(connection, transaction, rule); transaction.Commit();
    }
    private static void WriteRule(SqliteConnection connection, SqliteTransaction transaction, KeywordRule rule)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "INSERT INTO Rules(Id,Payload) VALUES($id,$data) ON CONFLICT(Id) DO UPDATE SET Payload=excluded.Payload;";
        command.Parameters.AddWithValue("$id", rule.Id); command.Parameters.AddWithValue("$data", Json(rule)); command.ExecuteNonQuery();
    }
    public void DeleteRule(string id)
    {
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Rules WHERE Id=$id;"; command.Parameters.AddWithValue("$id", id); command.ExecuteNonQuery();
    }
    public MessageRecord CommitReview(MessageRecord before, MessageRecord after, string action, bool remember, bool forget = false)
    {
        if(before.RawText!=after.RawText||before.GroupName!=after.GroupName||before.Fingerprint!=after.Fingerprint||before.Origin!=after.Origin||before.CreatedAt!=after.CreatedAt||before.NativeIdentity!=after.NativeIdentity||before.Id!=after.Id)
            throw new InvalidOperationException("复核不能改写消息原文或来源身份。");
        if(Json(before.Automatic)!=Json(after.Automatic))
            throw new InvalidOperationException("初始识别必须保留，重新分类只能更新当前结果。");
        if(before.ExcludedFromReports||before.ExcludedFromReports!=after.ExcludedFromReports||before.DispositionAt!=after.DispositionAt||before.DispositionNote!=after.DispositionNote)
            throw new InvalidOperationException("报告状态必须通过带原因的独立审计入口修改。");
        after = after with { Revision = before.Revision + 1 };
        using var connection = Open(); using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "UPDATE Messages SET Category=$category,ReviewStatus=$review,Revision=$revision,Payload=$payload WHERE Id=$id AND Revision=$before;";
        command.Parameters.AddWithValue("$category", (object?)after.Current.Category ?? DBNull.Value);
        command.Parameters.AddWithValue("$review", after.ReviewStatus.ToString()); command.Parameters.AddWithValue("$revision", after.Revision);
        command.Parameters.AddWithValue("$payload", Json(after)); command.Parameters.AddWithValue("$id", after.Id); command.Parameters.AddWithValue("$before", before.Revision);
        if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("记录已在其他窗口改变，请刷新后重试。");
        command.Parameters.Clear();
        // Remove stale experience from this message even if the user elects not to remember a new correction.
        command.CommandText = "DELETE FROM Memories WHERE SourceMessageId=$id;"; command.Parameters.AddWithValue("$id", before.Id); command.ExecuteNonQuery();
        if (remember && !forget)
        {
            var memory = new HumanMemory(after.ExperienceFingerprint, after.Current, after.Id);
            command.Parameters.Clear(); command.CommandText = "DELETE FROM Memories WHERE json_extract(Payload,'$.Fingerprint')=$hash;";
            command.Parameters.AddWithValue("$hash", after.ExperienceFingerprint); command.ExecuteNonQuery();
            command.Parameters.Clear(); command.CommandText = "INSERT INTO Memories(Fingerprint,SourceMessageId,Payload) VALUES($hash,$id,$data) ON CONFLICT(Fingerprint) DO UPDATE SET SourceMessageId=excluded.SourceMessageId,Payload=excluded.Payload;";
            command.Parameters.AddWithValue("$hash", after.ExperienceFingerprint); command.Parameters.AddWithValue("$id", after.Id); command.Parameters.AddWithValue("$data", Json(memory)); command.ExecuteNonQuery();
        }
        var review = new ReviewEvent(Guid.NewGuid().ToString("N"), after.Id, DateTimeOffset.Now, action, before.Current, after.Current, after.ReviewNote, remember && !forget)
        { BeforeRevision=before.Revision,AfterRevision=after.Revision,BeforeReview=before.ReviewStatus,AfterReview=after.ReviewStatus,BeforeExcluded=before.ExcludedFromReports,AfterExcluded=after.ExcludedFromReports };
        command.Parameters.Clear(); command.CommandText = "INSERT INTO Reviews(Id,MessageId,At,Payload) VALUES($id,$msg,$at,$data);";
        command.Parameters.AddWithValue("$id", review.Id); command.Parameters.AddWithValue("$msg", after.Id);
        command.Parameters.AddWithValue("$at", review.At.ToUniversalTime().ToString("O")); command.Parameters.AddWithValue("$data", Json(review)); command.ExecuteNonQuery();
        transaction.Commit(); return after;
    }
    public IReadOnlyList<ReviewEvent> History(string messageId)
    {
        using var connection = Open(); using var command = connection.CreateCommand(); command.CommandText = "SELECT Payload FROM Reviews WHERE MessageId=$id ORDER BY At DESC,Id DESC;";
        command.Parameters.AddWithValue("$id", messageId); using var reader = command.ExecuteReader(); var result = new List<ReviewEvent>();
        while (reader.Read()) result.Add(Read<ReviewEvent>(reader.GetString(0))); return result;
    }
    public void Backup(string destination)
    {
        if (Path.GetFullPath(destination).Equals(DatabasePath, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("备份位置不能与当前数据库相同。");
        var prior=InspectScope(destination);if(prior.HasData&&prior.Account!=BoundAccount)throw new InvalidOperationException("不能用当前账号备份覆盖另一个账号或未绑定的数据库。");
        using var source = Open(); using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(destination), Pooling = false }.ToString());
        target.Open(); source.BackupDatabase(target);
    }
    public void ClearMessages()
    {
        using var connection = Open(); using var command = connection.CreateCommand();
        using(var transaction=connection.BeginTransaction()){command.Transaction=transaction;command.CommandText="DELETE FROM Messages; DELETE FROM Settings WHERE Key LIKE 'reconciliation.v1.%';";command.ExecuteNonQuery();transaction.Commit();}
        command.Transaction=null;command.CommandText="VACUUM;";command.ExecuteNonQuery();
    }
}
