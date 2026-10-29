using System.Text.Json;

namespace HookSdkConnectionProbe;

public static class SdkMetadataDecoder
{
    public static ReadOnlySpan<byte> TrimTerminator(ReadOnlySpan<byte> frame)
    { while (!frame.IsEmpty && frame[^1] == 0) frame = frame[..^1]; return frame; }

    public static bool Envelope(ReadOnlySpan<byte> frame, out int type, out int dataStart, out int dataLength)
    {
        type = -1; dataStart = dataLength = 0;
        if (frame.IsEmpty || frame.Length > 262144) return false;
        try
        {
            var reader = new Utf8JsonReader(frame, new JsonReaderOptions { MaxDepth = 16 });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
            int seen = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) return false;
                bool isType = reader.ValueTextEquals("type"), isData = reader.ValueTextEquals("data");
                if (!reader.Read()) return false;
                if (isType) { if ((seen & 1) != 0 || !reader.TryGetInt32(out type)) return false; seen |= 1; }
                else if (isData)
                {
                    if ((seen & 2) != 0) return false; seen |= 2;
                    dataStart = checked((int)reader.TokenStartIndex); reader.Skip();
                    dataLength = checked((int)reader.BytesConsumed - dataStart);
                }
                else reader.Skip();
            }
            return reader.TokenType == JsonTokenType.EndObject && !reader.Read() && seen == 3;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return false; }
    }

    public static int? ProcessId(ReadOnlySpan<byte> data)
    {
        try
        {
            var reader = new Utf8JsonReader(data); int? pid = null;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) return null;
                bool isPid = reader.ValueTextEquals("pid"); if (!reader.Read()) return null;
                if (isPid) { if (pid.HasValue || !reader.TryGetInt32(out int value) || value <= 0) return null; pid = value; }
                else reader.Skip();
            }
            return pid;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    public static (int Matches, string? RoomId) ResolveGroup(ReadOnlySpan<byte> data, string name)
    {
        try
        {
            var reader = new Utf8JsonReader(data); int matches = 0; string? result = null;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) return (0, null);
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.StartObject) return (0, null);
                int fields = 0, idStart = 0, idLength = 0; bool nameMatches = false;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) return (0, null);
                    int field = reader.ValueTextEquals("nickname") ? 1 : reader.ValueTextEquals("wxid") ? 2 : 0;
                    if (field != 0 && (fields & field) != 0) return (0, null); fields |= field;
                    if (!reader.Read()) return (0, null);
                    if (field == 1) nameMatches = reader.TokenType == JsonTokenType.String && reader.ValueTextEquals(name);
                    else if (field == 2)
                    {
                        if (reader.TokenType != JsonTokenType.String) return (0, null);
                        idStart = checked((int)reader.TokenStartIndex); reader.Skip(); idLength = checked((int)reader.BytesConsumed - idStart);
                    }
                    else reader.Skip();
                }
                if (nameMatches && fields == 3)
                {
                    var idReader = new Utf8JsonReader(data.Slice(idStart, idLength)); idReader.Read();
                    string? id = idReader.GetString();
                    if (id == null || id.Length > 256 || !id.EndsWith("@chatroom", StringComparison.Ordinal) || id.Any(char.IsWhiteSpace)) return (0, null);
                    matches++; result = matches == 1 ? id : null;
                }
            }
            return (matches, result);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException) { return (0, null); }
    }

    public static bool IsTargetText(ReadOnlySpan<byte> data, string roomId)
    {
        try
        {
            var reader = new Utf8JsonReader(data); int seen = 0; bool target = false, text = false;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) return false;
                int field = reader.ValueTextEquals("room_wxid") ? 1 : reader.ValueTextEquals("wx_type") ? 2 : 0;
                if (field != 0 && (seen & field) != 0) return false; seen |= field;
                if (!reader.Read()) return false;
                if (field == 1) target = reader.TokenType == JsonTokenType.String && reader.ValueTextEquals(roomId);
                else if (field == 2) text = reader.TryGetInt32(out int value) && value == 1;
                else reader.Skip(); // Never decode msg, from_wxid, login fields, or arbitrary event text.
            }
            return seen == 3 && target && text;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return false; }
    }
}
