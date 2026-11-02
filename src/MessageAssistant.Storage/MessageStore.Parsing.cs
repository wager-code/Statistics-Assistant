using MessageAssistant.Core;
namespace MessageAssistant.Storage;
public sealed partial class MessageStore
{
 public ParserConfiguration ParsingConfiguration(){using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT Value FROM Settings WHERE Key='parsingConfiguration.v1';";var result=q.ExecuteScalar() is string text?Read<ParserConfiguration>(text):ParserConfiguration.Default;result.Validate();return result;}
 public void SaveParsingConfiguration(ParserConfiguration value){value.Validate();using var c=Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO Settings(Key,Value) VALUES('parsingConfiguration.v1',$value) ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value;";q.Parameters.AddWithValue("$value",Json(value));q.ExecuteNonQuery();}
 public ParserComparisonReport CompareParsingConfiguration(ParserConfiguration draft,CancellationToken cancellationToken=default)
 {
  draft.Validate();cancellationToken.ThrowIfCancellationRequested();
  // Capture config, rules, memories and the bounded sample from one SQLite read snapshot.
  // Do not call the normal submit/reclassify paths: they write history/outbox/receipts.
  using var c=Open();using var tx=c.BeginTransaction(deferred:true);using var q=c.CreateCommand();q.Transaction=tx;
  q.CommandText="SELECT Value FROM Settings WHERE Key='parsingConfiguration.v1';";
  var saved=q.ExecuteScalar() is string setting?Read<ParserConfiguration>(setting):ParserConfiguration.Default;
  saved.Validate();
  var rules=new List<KeywordRule>();q.CommandText="SELECT Payload FROM Rules ORDER BY Id;";
  using(var reader=q.ExecuteReader())while(reader.Read()){cancellationToken.ThrowIfCancellationRequested();rules.Add(Read<KeywordRule>(reader.GetString(0)));}
  var memories=new List<HumanMemory>();q.CommandText="SELECT Memories.Payload FROM Memories JOIN Messages ON Messages.Id=Memories.SourceMessageId WHERE coalesce(json_extract(Messages.Payload,'$.ExcludedFromReports'),0)=0;";
  using(var reader=q.ExecuteReader())while(reader.Read()){cancellationToken.ThrowIfCancellationRequested();memories.Add(Read<HumanMemory>(reader.GetString(0)));}
  q.CommandText="SELECT COUNT(*) FROM Messages;";long count=Convert.ToInt64(q.ExecuteScalar());
  var records=new List<MessageRecord>();q.CommandText="SELECT Payload FROM Messages ORDER BY CreatedAt DESC,Id DESC LIMIT $limit;";q.Parameters.AddWithValue("$limit",ParserComparison.MaxRecords);
  using(var reader=q.ExecuteReader())while(reader.Read()){cancellationToken.ThrowIfCancellationRequested();records.Add(Read<MessageRecord>(reader.GetString(0)));}
  var captured=DateTimeOffset.Now;tx.Commit();
  // Parse after releasing the read transaction, so live reception is not held up by trial work.
  return ParserComparison.Compare(records,count,saved,draft,rules,memories,captured,cancellationToken);
 }
}
