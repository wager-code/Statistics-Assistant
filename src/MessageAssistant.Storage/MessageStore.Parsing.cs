using MessageAssistant.Core;
namespace MessageAssistant.Storage;
public sealed partial class MessageStore
{
 public ParserConfiguration ParsingConfiguration(){using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT Value FROM Settings WHERE Key='parsingConfiguration.v1';";var result=q.ExecuteScalar() is string text?Read<ParserConfiguration>(text):ParserConfiguration.Default;result.Validate();return result;}
 public void SaveParsingConfiguration(ParserConfiguration value){value.Validate();using var c=Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO Settings(Key,Value) VALUES('parsingConfiguration.v1',$value) ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value;";q.Parameters.AddWithValue("$value",Json(value));q.ExecuteNonQuery();}
}
