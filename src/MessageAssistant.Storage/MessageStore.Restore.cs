using MessageAssistant.Core;
using Microsoft.Data.Sqlite;

namespace MessageAssistant.Storage;
public sealed partial class MessageStore
{
    public string RestoreBackup(string sourcePath, bool resumeConfiguredReception = false)
    {
        if (AutoReceiveConfiguredGroups()) throw new InvalidOperationException("请先关闭自动接收，并等待接收停止后再恢复。");
        sourcePath = Path.GetFullPath(sourcePath);
        if (sourcePath.Equals(DatabasePath, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("不能使用当前数据库覆盖自身。");
        if (!File.Exists(sourcePath) || new FileInfo(sourcePath).Length > 256L * 1024 * 1024) throw new ArgumentException("请选择不超过256MB的本软件V0.8及以后数据库备份。");
        string staging = DatabasePath + ".restore-" + Guid.NewGuid().ToString("N") + ".db";
        try
        {
            using (var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
            using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = staging, Pooling = false }.ToString()))
            {
                source.Open(); ValidateBackup(source,BoundAccount); target.Open(); source.BackupDatabase(target);
            }
            var candidate = new MessageStore(staging,BoundAccount);
            candidate.SuppressPendingAlerts(AlertDelivery.Expired);
            // The normal UI confirms replacement of the saved group configuration
            // and resumes it automatically. Diagnostic callers keep reception off.
            candidate.SaveAutoReceiveConfiguredGroups(resumeConfiguredReception);
            foreach (var target in candidate.MonitorTargets()) MonitorTarget.Validate(target);
            string preserved = DatabasePath + ".before-restore-" + Guid.NewGuid().ToString("N") + ".db";
            Backup(preserved);
            using (var source = candidate.Open()) using (var target = Open()) source.BackupDatabase(target);
            return preserved;
        }
        finally
        {
            if (File.Exists(staging)) File.Delete(staging);
            // Only this unique staging copy's migration backup, never the original or pre-restore backup.
            foreach (string backup in Directory.GetFiles(Path.GetDirectoryName(staging)!, Path.GetFileName(staging) + ".pre-audit-v2-*.db")) File.Delete(backup);
        }
    }
    private static void ValidateBackup(SqliteConnection source,AccountKey? expectedAccount,SqliteTransaction? transaction=null)
    {
        using var query = source.CreateCommand();
        query.Transaction=transaction;
        query.CommandText = "PRAGMA quick_check;";
        if (query.ExecuteScalar()?.ToString() != "ok") throw new InvalidDataException("数据库完整性检查失败。");
        query.CommandText = "PRAGMA user_version;";
        int version = Convert.ToInt32(query.ExecuteScalar());
        if (version is not (2 or 3 or 4)) throw new InvalidDataException("仅支持本软件schema2–4备份，请勿选择微信数据库。");
        query.CommandText = "SELECT name,type,sql FROM sqlite_master WHERE name NOT LIKE 'sqlite_%';";
        var tables = new HashSet<string>(StringComparer.Ordinal);
        using (var reader = query.ExecuteReader()) while (reader.Read())
        {
            string name = reader.GetString(0), type = reader.GetString(1), sql = reader.IsDBNull(2) ? "" : reader.GetString(2);
            if (type is not ("table" or "index") || sql.Contains("VIRTUAL", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("备份含不支持的数据库对象。");
            if (type == "table") tables.Add(name);
        }
        bool hasAlerts=tables.Remove("Alerts");
        if (!tables.SetEquals(["Messages", "Rules", "Memories", "Reviews", "Settings", "NativeReceipts", "MonitorTargets"])) throw new InvalidDataException("这不是本软件的完整数据库备份。");
        query.CommandText="SELECT Value FROM Settings WHERE Key='accountWorkspace';";string? owner=query.ExecuteScalar() as string;
        if(version==4&&owner is null||version<4&&owner!=null)throw new InvalidDataException("备份版本与账号归属标记不一致。");
        AccountKey? account=owner is null?null:AccountKey.Parse(owner);
        if(account!=expectedAccount)throw new InvalidDataException("备份属于其他账号或归属未确认，不能恢复到当前账号工作区。");
        query.CommandText="SELECT Value FROM Settings WHERE Key='parsingConfiguration.v1';";if(query.ExecuteScalar() is string parsing)Read<ParserConfiguration>(parsing).Validate();
        query.CommandText="SELECT Key,Value FROM Settings WHERE Key LIKE 'reconciliation.v1.%';";
        using(var reader=query.ExecuteReader())while(reader.Read()){var snapshot=Read<ReconciliationSnapshot>(reader.GetString(1));snapshot.Validate(expectedAccount?.Value??"unassigned");if(reader.GetString(0)!=ReconciliationPrefix+snapshot.Id)throw new InvalidDataException("备份快照索引不一致。");}
        if(hasAlerts){query.CommandText="SELECT A.Id,A.MessageId,A.Delivery,A.Payload,M.Id,A.At FROM Alerts A LEFT JOIN Messages M ON M.Id=A.MessageId;";using var reader=query.ExecuteReader();while(reader.Read()){var alert=Read<AlertRecord>(reader.GetString(3));if(reader.IsDBNull(4)||alert.Id!=reader.GetString(0)||alert.MessageId!=reader.GetString(1)||alert.Delivery.ToString()!=reader.GetString(2)||alert.At.ToUniversalTime().ToString("O")!=reader.GetString(5)||!Enum.IsDefined(alert.Delivery)||alert.RuleNames is null||alert.RuleNames.Length is <1 or >30||alert.RuleNames.Any(x=>string.IsNullOrWhiteSpace(x)||x.Length>100)||alert.ErrorCode?.Length>80)throw new InvalidDataException("备份含无效提醒记录。");}}
        query.CommandText = "PRAGMA foreign_key_check;";
        using (var reader = query.ExecuteReader()) if (reader.Read()) throw new InvalidDataException("备份存在损坏的记录引用。");
        query.CommandText = "SELECT Payload FROM Messages;";
        using (var reader = query.ExecuteReader()) while (reader.Read())
        {
            var message = Read<MessageRecord>(reader.GetString(0));
            if(message.Origin==MessageOrigin.WeChatPrivate&&(version!=4||message.NativeIdentity?.Kind!=ConversationKind.Direct))throw new InvalidDataException("私聊备份缺少有效账号归属或会话类型。");
            if (string.IsNullOrWhiteSpace(message.Id) || message.RawText is null || message.Current is null || message.Automatic is null || !Enum.IsDefined(message.Origin) || !Enum.IsDefined(message.ReviewStatus) || (message.ExcludedFromReports && string.IsNullOrWhiteSpace(message.DispositionNote))) throw new InvalidDataException("备份存在不完整的消息或报告状态。");
        }
        foreach (string table in new[] { "Rules", "Memories", "Reviews", "MonitorTargets" })
        {
            query.CommandText = $"SELECT Payload FROM {table};";
            using var reader = query.ExecuteReader();
            while (reader.Read()) switch (table)
            {
                case "Rules": _ = Read<KeywordRule>(reader.GetString(0)); break;
                case "Memories": _ = Read<HumanMemory>(reader.GetString(0)); break;
                case "Reviews": _ = Read<ReviewEvent>(reader.GetString(0)); break;
                case "MonitorTargets": MonitorTarget.Validate(Read<MonitorTarget>(reader.GetString(0))); break;
            }
        }
    }
}
