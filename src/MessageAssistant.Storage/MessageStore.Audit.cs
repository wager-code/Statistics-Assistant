using MessageAssistant.Core;

namespace MessageAssistant.Storage;
public sealed partial class MessageStore
{
    public MessageRecord SetReportDisposition(string id, int expectedRevision, bool excluded, string note)
    {
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 1000) throw new ArgumentException("请填写1–1000字的操作原因。");
        using var connection = Open(); using var transaction = connection.BeginTransaction(); using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT Payload FROM Messages WHERE Id=$id;"; command.Parameters.AddWithValue("$id", id);
        var payload = command.ExecuteScalar() as string ?? throw new InvalidOperationException("记录已删除，请刷新。");
        var before = Read<MessageRecord>(payload);
        if (before.Revision != expectedRevision) throw new InvalidOperationException("记录已改变，请刷新并重新核对后操作。");
        if (before.ExcludedFromReports == excluded) throw new InvalidOperationException("报告状态已经是目标状态，无需重复操作。");
        var after = before with { ExcludedFromReports = excluded, DispositionNote = note.Trim(), DispositionAt = DateTimeOffset.Now, Revision = checked(before.Revision + 1) };
        command.CommandText = "UPDATE Messages SET Payload=$payload,Revision=$after WHERE Id=$id AND Revision=$before;";
        command.Parameters.AddWithValue("$payload", Json(after)); command.Parameters.AddWithValue("$after", after.Revision); command.Parameters.AddWithValue("$before", expectedRevision);
        if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("记录已改变，本次操作未应用。");
        var entry = new ReviewEvent(Guid.NewGuid().ToString("N"), id, after.DispositionAt.Value, excluded ? "排除报告" : "恢复纳入报告", before.Current, after.Current, after.DispositionNote)
        { BeforeRevision = before.Revision, AfterRevision = after.Revision, BeforeReview = before.ReviewStatus, AfterReview = after.ReviewStatus, BeforeExcluded = before.ExcludedFromReports, AfterExcluded = after.ExcludedFromReports };
        command.Parameters.Clear(); command.CommandText = "INSERT INTO Reviews(Id,MessageId,At,Payload) VALUES($id,$message,$at,$payload);";
        command.Parameters.AddWithValue("$id", entry.Id); command.Parameters.AddWithValue("$message", id); command.Parameters.AddWithValue("$at", entry.At.ToUniversalTime().ToString("O")); command.Parameters.AddWithValue("$payload", Json(entry)); command.ExecuteNonQuery();
        transaction.Commit(); return after;
    }
    public RecordAuditSnapshot GetAuditSnapshot(OverviewFilter filter, AuditSelection selection = AuditSelection.All, CancellationToken cancellationToken = default)
    {
        filter.Window?.Validate(); cancellationToken.ThrowIfCancellationRequested(); if (!Enum.IsDefined(selection)) throw new ArgumentException("核对状态无效。");
        using var connection = Open(); using var transaction = connection.BeginTransaction(deferred: true); using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = $"SELECT Payload FROM Messages WHERE {TimeFilterSql} AND {TextFilterSql} ORDER BY CreatedAt DESC,Id DESC;";
        BindTime(command, filter.Window, filter.IncludeSynthetic); command.Parameters.AddWithValue("$group", filter.Group); command.Parameters.AddWithValue("$q", filter.Query);
        var all = new List<MessageRecord>(); using (var reader = command.ExecuteReader()) while (reader.Read()) { cancellationToken.ThrowIfCancellationRequested(); var record=Read<MessageRecord>(reader.GetString(0));if(MessageClassification.Matches(record,filter))all.Add(record); }
        var selected = all.Where(x => RecordAudit.Matches(x, selection)).ToArray(); var ids = selected.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var history = selected.ToDictionary(x => x.Id, _ => new List<ReviewEvent>(), StringComparer.Ordinal);
        command.CommandText = $"SELECT r.MessageId,r.Payload FROM Reviews r JOIN Messages m ON m.Id=r.MessageId WHERE {TimeFilterSql} AND {TextFilterSql.Replace("Messages.","m.",StringComparison.Ordinal)} ORDER BY r.At DESC,r.Id DESC;";
        using (var reader = command.ExecuteReader()) while (reader.Read()) { cancellationToken.ThrowIfCancellationRequested(); if (ids.Contains(reader.GetString(0))) history[reader.GetString(0)].Add(Read<ReviewEvent>(reader.GetString(1))); }
        transaction.Commit();
        return new(filter, selection, new(all.Count, all.LongCount(x => x.AuditState == RecordAuditState.Pending), all.LongCount(x => x.AuditState == RecordAuditState.Reviewed), all.LongCount(x => x.AuditState == RecordAuditState.Excluded)),
            Array.AsReadOnly(selected), history.ToDictionary(x => x.Key, x => (IReadOnlyList<ReviewEvent>)x.Value.AsReadOnly(), StringComparer.Ordinal), DateTimeOffset.Now);
    }
}
