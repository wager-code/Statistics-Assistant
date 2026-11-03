using MessageAssistant.Core;

namespace MessageAssistant.Storage;

public sealed partial class MessageStore
{
    public OverviewWorkspace GetOverviewWorkspace(OverviewFilter filter, CancellationToken cancellationToken = default)
    {
        filter.Window?.Validate(); cancellationToken.ThrowIfCancellationRequested();
        using var connection = Open(); using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = $"SELECT Payload FROM Messages WHERE {TimeFilterSql} AND {TextFilterSql} ORDER BY CreatedAt DESC,Id DESC;";
        BindTime(command, filter.Window, filter.IncludeSynthetic);
        command.Parameters.AddWithValue("$group", filter.Group); command.Parameters.AddWithValue("$q", filter.Query);
        var overview = new OverviewAccumulator(filter); var board = new NumberBoardAccumulator(filter);
        var recent = new List<MessageRecord>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var message = Read<MessageRecord>(reader.GetString(0)); if(!MessageClassification.Matches(message,filter))continue; board.Add(message);
                overview.Add(new(message.CreatedAt, message.GroupName, message.Current.Category, message.ReviewStatus, message.Origin){GroupId=message.NativeIdentity?.RoomId,ManualSessionId=message.ManualSessionId});
                if (recent.Count < 6) recent.Add(message);
            }
        }
        transaction.Commit(); return new(overview.Finish(recent, DateTimeOffset.UtcNow), board.Finish());
    }

    // Delete the approved snapshot only. A review/edit while the dialog is open cancels the whole batch.
    public int DeleteRecords(IReadOnlyList<MessageKey> keys)
    {
        if (keys.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count() != keys.Count) throw new ArgumentException("删除清单存在重复记录。");
        using var connection = Open(); using var transaction = connection.BeginTransaction();
        foreach (var key in keys)
        {
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "DELETE FROM Messages WHERE Id=$id AND Revision=$revision;";
            command.Parameters.AddWithValue("$id", key.Id); command.Parameters.AddWithValue("$revision", key.Revision);
            if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("消息已被修改或删除，本次删除已取消；请刷新后重试。");
        }
        transaction.Commit(); return keys.Count;
    }
}
