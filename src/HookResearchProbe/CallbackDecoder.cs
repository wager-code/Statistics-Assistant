using System.Text.Json;

namespace HookResearchProbe;

public enum CallbackStatus { TargetText, OtherRoom, Unsupported, Invalid, NotAuthorized, Stale }
public sealed record HookText(string RoomId, string SenderId, string RawText, DateTimeOffset ObservedAt,
    bool Synthetic, string? WeChatMessageId = null);
public sealed record CallbackResult(CallbackStatus Status, HookText? Message = null, bool BodyMaterialized = false);
public sealed record ReadLease(long Epoch, string RoomId, bool Synthetic);

public sealed class CallbackSession
{
    private readonly object gate = new();
    private ReadLease? lease;
    private long epoch;

    public ReadLease Authorize(string roomId, bool explicitConsent, bool synthetic)
    {
        if (!explicitConsent) throw new InvalidOperationException("Explicit target consent is required.");
        if (roomId.Length > 256 || !roomId.EndsWith("@chatroom", StringComparison.Ordinal) ||
            roomId.Length <= "@chatroom".Length || roomId.Any(char.IsWhiteSpace))
            throw new ArgumentException("An exact room ID is required.");
        lock (gate) return lease = new(++epoch, roomId, synthetic);
    }

    public void Revoke() { lock (gate) { ++epoch; lease = null; } }
    public CallbackResult Read(ReadLease current, ReadOnlySpan<byte> frame)
    {
        lock (gate) if (lease != current) return new(CallbackStatus.NotAuthorized);
        var decoded = CallbackDecoder.Decode(frame, current.RoomId, current.Synthetic);
        lock (gate) return lease == current ? decoded : new(CallbackStatus.Stale);
    }

    public OpenHookBatch ReadOpenHook(ReadLease current, ReadOnlySpan<byte> frame, DateTimeOffset observedAt)
    {
        lock (gate) if (lease != current) return new(CallbackStatus.NotAuthorized, []);
        var decoded = OpenHookCallbackDecoder.Decode(frame, current.RoomId, current.Synthetic, observedAt);
        lock (gate) return lease == current ? decoded : new(CallbackStatus.Stale, [], BodyMaterialized: decoded.BodyMaterialized);
    }
}

public static class CallbackDecoder
{
    public const int MaxFrameBytes = 262144;
    public const int MaxTextLength = 32768;

    public static CallbackResult Decode(ReadOnlySpan<byte> frame, string roomId, bool synthetic)
    {
        if (frame.IsEmpty || frame.Length > MaxFrameBytes) return new(CallbackStatus.Invalid);
        try
        {
            // Pass 1: validate framing and read only routing metadata. Never GetString on msg/sender here.
            var reader = new Utf8JsonReader(frame, new JsonReaderOptions { MaxDepth = 16 });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return new(CallbackStatus.Invalid);
            int rootSeen = 0, dataSeen = 0, messageType = -1, textType = -1;
            int bodyStart = 0, bodyLength = 0, senderStart = 0, senderLength = 0;
            string? actualRoom = null;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) return new(CallbackStatus.Invalid);
                bool type = reader.ValueTextEquals("type"), data = reader.ValueTextEquals("data");
                if (!reader.Read()) return new(CallbackStatus.Invalid);
                if (type)
                {
                    if ((rootSeen & 1) != 0 || !reader.TryGetInt32(out messageType)) return new(CallbackStatus.Invalid);
                    rootSeen |= 1;
                }
                else if (data)
                {
                    if ((rootSeen & 2) != 0 || reader.TokenType != JsonTokenType.StartObject) return new(CallbackStatus.Invalid);
                    rootSeen |= 2;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) return new(CallbackStatus.Invalid);
                        int field = reader.ValueTextEquals("room_wxid") ? 1 : reader.ValueTextEquals("wx_type") ? 2 :
                            reader.ValueTextEquals("msg") ? 4 : reader.ValueTextEquals("from_wxid") ? 8 : 0;
                        if (field != 0 && (dataSeen & field) != 0) return new(CallbackStatus.Invalid);
                        dataSeen |= field;
                        if (!reader.Read()) return new(CallbackStatus.Invalid);
                        if (field == 1)
                        {
                            if (reader.TokenType != JsonTokenType.String || reader.ValueSpan.Length > 1024) return new(CallbackStatus.Invalid);
                            actualRoom = reader.GetString();
                        }
                        else if (field == 2)
                        {
                            if (!reader.TryGetInt32(out textType)) return new(CallbackStatus.Invalid);
                        }
                        else if (field is 4 or 8)
                        {
                            var start = checked((int)reader.TokenStartIndex);
                            reader.Skip();
                            var length = checked((int)reader.BytesConsumed - start);
                            if (field == 4) { bodyStart = start; bodyLength = length; }
                            else { senderStart = start; senderLength = length; }
                        }
                        else reader.Skip();
                    }
                }
                else reader.Skip();
            }
            if (reader.TokenType != JsonTokenType.EndObject || reader.Read() || rootSeen != 3)
                return new(CallbackStatus.Invalid);
            if (!string.Equals(actualRoom, roomId, StringComparison.Ordinal)) return new(CallbackStatus.OtherRoom);
            if (messageType != 11046 || textType != 1) return new(CallbackStatus.Unsupported);
            if ((dataSeen & 15) != 15) return new(CallbackStatus.Invalid);

            // Pass 2 is reachable only for an exact authorized group and supported event.
            // Use only the exact data.msg/from_wxid spans located in pass 1. Unknown objects cannot override them.
            reader = new Utf8JsonReader(frame.Slice(bodyStart, bodyLength));
            if (!reader.Read() || reader.TokenType != JsonTokenType.String) return new(CallbackStatus.Invalid);
            string? text = reader.GetString();
            reader = new Utf8JsonReader(frame.Slice(senderStart, senderLength));
            if (!reader.Read() || reader.TokenType != JsonTokenType.String) return new(CallbackStatus.Invalid, BodyMaterialized: true);
            string? sender = reader.GetString();
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength || string.IsNullOrWhiteSpace(sender) || sender.Length > 256)
                return new(CallbackStatus.Invalid, BodyMaterialized: true);
            return new(CallbackStatus.TargetText, new(roomId, sender, text, DateTimeOffset.Now, synthetic), true);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        { return new(CallbackStatus.Invalid); }
    }
}
