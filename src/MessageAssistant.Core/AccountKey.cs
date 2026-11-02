using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MessageAssistant.Core;

// A local storage key, not a login credential and not proof of account identity.
// Only an independently verified account provider may supply the stable ID.
[JsonConverter(typeof(AccountKeyJsonConverter))]
public sealed record AccountKey
{
    public string Value {get;}
    private AccountKey(string value)=>Value=value;
    public static AccountKey FromStableIdentity(string stableId)
    {
        if(string.IsNullOrWhiteSpace(stableId)||stableId.Length>255||stableId.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'&&c!='-'))throw new ArgumentException("需要已核实的稳定账号标识，不能使用昵称或路径。");
        return new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("WeChatAccountWorkspace\0"+stableId))));
    }
    public static AccountKey Parse(string value)
    {
        if(value is null||value.Length!=64||value.Any(c=>!char.IsAsciiHexDigit(c)))throw new ArgumentException("账号存储标识无效。");
        return new(value.ToUpperInvariant());
    }
    public override string ToString()=>"[local account workspace]";
}
public sealed class AccountKeyJsonConverter : JsonConverter<AccountKey>
{
    public override AccountKey Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)=>AccountKey.Parse(reader.GetString()??"");
    public override void Write(Utf8JsonWriter writer,AccountKey value,JsonSerializerOptions options)=>writer.WriteStringValue(value.Value);
}
