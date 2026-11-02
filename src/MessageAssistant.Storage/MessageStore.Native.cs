using MessageAssistant.Core;

namespace MessageAssistant.Storage;
public sealed partial class MessageStore
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,object> NativeWriters=new(StringComparer.OrdinalIgnoreCase);
    // Keep only an opaque identity tombstone after message deletion, so a replay cannot resurrect it.
    internal NativeSubmitResult CommitNative(MessageRecord message,MonitorTarget expected)
    {
        // Serialize ingress writes for the same database, even when callers
        // use different store instances. Keep permission/revision checks inside
        // the transaction after waiting; never retry an uncertain commit.
        lock(NativeWriters.GetOrAdd(DatabasePath,static _=>new object()))return CommitNativeTransaction(message,expected);
    }
    private NativeSubmitResult CommitNativeTransaction(MessageRecord message,MonitorTarget expected)
    {
        if(message.NativeIdentity is null||message.Origin!=(message.NativeIdentity.Kind==ConversationKind.Group?MessageOrigin.WeChatGroup:MessageOrigin.WeChatPrivate)||message.NativeIdentity.Kind==ConversationKind.Direct&&BoundAccount is null)throw new InvalidDataException("需要经过账号和会话身份校验的微信消息。");
        using var connection=Open();using var transaction=connection.BeginTransaction();using var command=connection.CreateCommand();command.Transaction=transaction;
        command.CommandText="SELECT Payload FROM MonitorTargets WHERE Key=$key;";command.Parameters.AddWithValue("$key",expected.Key);
        var saved=command.ExecuteScalar() as string;
        if(saved is null)return new(NativeSubmitDecision.NotAuthorized);
        var actual=Read<MonitorTarget>(saved);
        if(actual.Kind!=message.NativeIdentity.Kind||!actual.IsEnabled||actual.Source=="Synthetic"||actual.TargetId!=message.NativeIdentity.RoomId||actual.Revision!=expected.Revision)return new(NativeSubmitDecision.NotAuthorized);
        command.Parameters.Clear();command.CommandText="SELECT Value FROM Settings WHERE Key='autoReceiveConfiguredGroups';";var receivePreference=command.ExecuteScalar();
        if(receivePreference is not null&&receivePreference.ToString()!="1")return new(NativeSubmitDecision.NotAuthorized);
        command.Parameters.Clear();command.CommandText="SELECT RecordId FROM NativeReceipts WHERE Identity=$identity;";command.Parameters.AddWithValue("$identity",message.Fingerprint);
        if(command.ExecuteScalar() is string existingId){
            command.Parameters.Clear();command.CommandText="SELECT Payload FROM Messages WHERE Id=$id;";command.Parameters.AddWithValue("$id",existingId);
            if(command.ExecuteScalar() is not string payload)return new(NativeSubmitDecision.DeletedReplay);
            var existing=Read<MessageRecord>(payload);
            if(existing.RawText!=message.RawText||existing.NativeIdentity?.SentAt!=message.NativeIdentity.SentAt||existing.NativeIdentity?.RoomId!=message.NativeIdentity.RoomId||existing.NativeIdentity?.ServerId!=message.NativeIdentity.ServerId)
                throw new InvalidDataException("同一微信消息ID对应不同原文或时间，已停止接收。");
            return new(NativeSubmitDecision.Duplicate,existing);
        }
        command.Parameters.Clear();command.CommandText="INSERT INTO Messages(Id,Fingerprint,GroupName,Body,Category,ReviewStatus,Origin,CreatedAt,Revision,Payload) VALUES($id,$hash,$group,$body,$category,$review,$origin,$at,$revision,$payload);";
        BindMessage(command,message);command.ExecuteNonQuery();
        command.Parameters.Clear();command.CommandText="INSERT INTO NativeReceipts(Identity,RecordId) VALUES($identity,$record);";command.Parameters.AddWithValue("$identity",message.Fingerprint);command.Parameters.AddWithValue("$record",message.Id);command.ExecuteNonQuery();
        QueueAlert(connection,transaction,message,DateTimeOffset.Now);
        transaction.Commit();return new(NativeSubmitDecision.Added,message);
    }
}
