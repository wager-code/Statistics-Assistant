using System.Globalization;
using MessageAssistant.Core;
using Microsoft.Data.Sqlite;

namespace MessageAssistant.Storage;

public sealed partial class MessageStore
{
    private const string TimeFilterSql = "($from IS NULL OR CreatedAt >= $from) AND ($until IS NULL OR CreatedAt < $until) AND ($includeDemo=1 OR Origin<>'Synthetic')";
    private const string GroupFilterSql = "($group='' OR (substr($group,1,8)='session:' AND (json_extract(Messages.Payload,'$.ManualSessionId')=substr($group,9,32) OR (json_extract(Messages.Payload,'$.ManualSessionId') IS NULL AND length($group)>41 AND GroupName=substr($group,42)))) OR (substr($group,1,11)='group-name:' AND GroupName=substr($group,12)) OR (substr($group,1,8)<>'session:' AND substr($group,1,11)<>'group-name:' AND (instr(lower(GroupName),lower($group))>0 OR json_extract(Messages.Payload,'$.NativeIdentity.RoomId')=$group)))";
    private const string TextFilterSql = "($q='' OR instr(lower(Body),lower($q))>0 OR instr(lower(coalesce(Category,'')),lower($q))>0) AND "+GroupFilterSql;
    private static void BindTime(SqliteCommand command, TimeWindow? window, bool includeSynthetic)
    {
        command.Parameters.AddWithValue("$from", window is null ? DBNull.Value : OverviewTime.Iso(window.From));
        command.Parameters.AddWithValue("$until", window is null ? DBNull.Value : OverviewTime.Iso(window.Until));
        command.Parameters.AddWithValue("$includeDemo", includeSynthetic ? 1 : 0);
    }
    public OverviewSnapshot GetOverview(OverviewFilter filter, CancellationToken cancellationToken = default)
    {
        if(filter.Market.Length>0||filter.Play.Length>0)return GetOverviewWorkspace(filter,cancellationToken).Statistics;
        filter.Window?.Validate(); cancellationToken.ThrowIfCancellationRequested();
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = $"SELECT CreatedAt,GroupName,Category,ReviewStatus,Origin,json_extract(Payload,'$.NativeIdentity.RoomId'),json_extract(Payload,'$.ManualSessionId') FROM Messages WHERE {TimeFilterSql} AND {TextFilterSql} ORDER BY CreatedAt;";
        BindTime(command, filter.Window, filter.IncludeSynthetic);
        command.Parameters.AddWithValue("$group", filter.Group); command.Parameters.AddWithValue("$q", filter.Query);
        var accumulator = new OverviewAccumulator(filter);
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                accumulator.Add(new(DateTimeOffset.Parse(reader.GetString(0), CultureInfo.InvariantCulture), reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2), Enum.Parse<ReviewStatus>(reader.GetString(3)), Enum.Parse<MessageOrigin>(reader.GetString(4))){GroupId=reader.IsDBNull(5)?null:reader.GetString(5),ManualSessionId=reader.IsDBNull(6)?null:reader.GetString(6)});
            }
        }
        // Recent rows are read in the same snapshot as all aggregate counts.
        command.CommandText = $"SELECT Payload FROM Messages WHERE {TimeFilterSql} AND {TextFilterSql} ORDER BY CreatedAt DESC,Id DESC LIMIT 6;";
        var recent = new List<MessageRecord>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read()) { cancellationToken.ThrowIfCancellationRequested(); recent.Add(Read<MessageRecord>(reader.GetString(0))); }
        }
        transaction.Commit();
        return accumulator.Finish(recent, DateTimeOffset.UtcNow);
    }
}
