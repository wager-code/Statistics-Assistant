using System.Text.Json;

namespace HookResearchProbe;

// Independently implemented from the observed JSON wire format, not vendor native code.
// Source: mosheng20205/WechatHook4.1.10.27, commit 713ec7d6f01d858e067a623c9bf2cda64d0d3e19,
// src/inline_weixin_dll_load.cpp:3673. Transport and native source authentication are outside this decoder.
public sealed record OpenHookDelivery(HookText Message, string RecognitionText, bool SenderReportedAsMember)
{
    public DateTimeOffset? SentAt => null; // Upstream "time" is GetTickCount64, not Unix time.
    public bool SuitableForAutomaticAccounting => false; // Upstream msgsvrid is a constant zero.
}

public sealed record OpenHookBatch(CallbackStatus Status, OpenHookDelivery[] Messages,
    int IgnoredRooms = 0, int UnsupportedItems = 0, bool BodyMaterialized = false);

public static class OpenHookCallbackDecoder
{
    public const int MaxItems = 128;
    private sealed record Route(int Command, int Type, string Room, string From,
        int BodyStart, int BodyLength, int SenderStart, int SenderLength);

    public static OpenHookBatch Decode(ReadOnlySpan<byte> frame, string roomId, bool synthetic, DateTimeOffset observedAt)
    {
        bool materialized = false;
        if (string.IsNullOrWhiteSpace(roomId) || roomId.Length > 256 || !roomId.EndsWith("@chatroom", StringComparison.Ordinal) ||
            roomId.Length <= "@chatroom".Length || roomId.Any(char.IsWhiteSpace)) return new(CallbackStatus.NotAuthorized, []);
        if (frame.IsEmpty || frame.Length > CallbackDecoder.MaxFrameBytes) return Invalid();
        try
        {
            // Validate the entire envelope and every item's routing before materializing any body.
            var r = new Utf8JsonReader(frame, new JsonReaderOptions { MaxDepth = 16 });
            if (!r.Read() || r.TokenType != JsonTokenType.StartObject) return Invalid();
            int seen = 0, declared = -1, direction = -1;
            var routes = new List<Route>();
            while (r.Read() && r.TokenType != JsonTokenType.EndObject)
            {
                if (r.TokenType != JsonTokenType.PropertyName) return Invalid();
                int field = r.ValueTextEquals("msgnumber") ? 1 : r.ValueTextEquals("sendorrecv") ? 2 : r.ValueTextEquals("msglist") ? 4 : 0;
                if (field != 0 && (seen & field) != 0) return Invalid();
                seen |= field;
                if (!r.Read()) return Invalid();
                if (field is 1 or 2)
                {
                    if (!r.TryGetInt32(out int value)) return Invalid();
                    if (field == 1) declared = value; else direction = value;
                }
                else if (field == 4)
                {
                    if (r.TokenType != JsonTokenType.StartArray) return Invalid();
                    while (r.Read() && r.TokenType != JsonTokenType.EndArray)
                    {
                        if (routes.Count >= MaxItems || !ReadRoute(ref r, out var route)) return Invalid();
                        routes.Add(route!);
                    }
                    if (r.TokenType != JsonTokenType.EndArray) return Invalid();
                }
                else r.Skip();
            }
            if (r.TokenType != JsonTokenType.EndObject || r.Read() || seen != 7 || declared != routes.Count || declared < 1)
                return Invalid();
            if (direction != 2) return new(CallbackStatus.Unsupported, []);

            int ignored = 0, unsupported = 0;
            var deliveries = new List<OpenHookDelivery>();
            foreach (var route in routes)
            {
                if (!string.Equals(route.Room, roomId, StringComparison.Ordinal) ||
                    !string.Equals(route.From, roomId, StringComparison.Ordinal)) { ignored++; continue; }
                if (route.Command != 5 || route.Type != 1) { unsupported++; continue; }
                string? body = ReadString(frame.Slice(route.BodyStart, route.BodyLength), CallbackDecoder.MaxTextLength, out bool bodyRead);
                materialized |= bodyRead;
                string? sender = ReadString(frame.Slice(route.SenderStart, route.SenderLength), 256, out _);
                if (string.IsNullOrWhiteSpace(body) || string.IsNullOrWhiteSpace(sender)) return Invalid(materialized);
                bool member = !string.Equals(sender, roomId, StringComparison.Ordinal) && !sender.EndsWith("@chatroom", StringComparison.Ordinal);
                // Preserve source text. Remove only an exact source-reported member prefix in the recognition view.
                string prefix = sender + ":\n";
                string recognition = member && body.StartsWith(prefix, StringComparison.Ordinal) ? body[prefix.Length..] : body;
                deliveries.Add(new(new(roomId, sender, body, observedAt, synthetic), recognition, member));
            }
            var status = deliveries.Count > 0 ? CallbackStatus.TargetText : unsupported > 0 ? CallbackStatus.Unsupported : CallbackStatus.OtherRoom;
            return new(status, deliveries.ToArray(), ignored, unsupported, materialized);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or OverflowException)
        { return Invalid(materialized); }
    }

    private static bool ReadRoute(ref Utf8JsonReader r, out Route? route)
    {
        route = null;
        if (r.TokenType != JsonTokenType.StartObject) return false;
        int seen = 0, command = -1, type = -1, bs = 0, bl = 0, ss = 0, sl = 0;
        string? room = null, from = null;
        while (r.Read() && r.TokenType != JsonTokenType.EndObject)
        {
            if (r.TokenType != JsonTokenType.PropertyName) return false;
            int field = r.ValueTextEquals("cmdId") ? 1 : r.ValueTextEquals("msgtype") ? 2 :
                r.ValueTextEquals("room") ? 4 : r.ValueTextEquals("fromid") ? 8 :
                r.ValueTextEquals("msg") ? 16 : r.ValueTextEquals("sender") ? 32 : r.ValueTextEquals("msgsvrid") ? 64 :
                r.ValueTextEquals("time") ? 128 : 0;
            if (field != 0 && (seen & field) != 0) return false;
            seen |= field;
            if (!r.Read()) return false;
            if (field is 1 or 2)
            {
                if (!r.TryGetInt32(out var number)) return false;
                if (field == 1) command = number; else type = number;
            }
            else if (field is 4 or 8)
            {
                if (r.TokenType != JsonTokenType.String || r.ValueSpan.Length > 1536) return false;
                var value = r.GetString();
                if (value is null || value.Length > 256) return false;
                if (field == 4) room = value; else from = value;
            }
            else if (field is 16 or 32)
            {
                int start = checked((int)r.TokenStartIndex);
                r.Skip(); // Non-target bodies and senders are never GetString'd.
                int length = checked((int)r.BytesConsumed - start);
                if (field == 16) { bs = start; bl = length; } else { ss = start; sl = length; }
            }
            else if (field == 64)
            {
                // A nonzero ID would be a new, unverified schema. Never silently trust it for deduplication.
                if (!r.TryGetUInt64(out var id) || id != 0) return false;
            }
            else if (field == 128) { if (!r.TryGetUInt64(out _)) return false; }
            else r.Skip();
        }
        if (r.TokenType != JsonTokenType.EndObject || (seen & 127) != 127) return false;
        route = new(command, type, room!, from!, bs, bl, ss, sl);
        return true;
    }

    private static string? ReadString(ReadOnlySpan<byte> token, int maxChars, out bool materialized)
    {
        materialized = false;
        if (token.Length > maxChars * 6 + 2) return null;
        var r = new Utf8JsonReader(token);
        if (!r.Read() || r.TokenType != JsonTokenType.String) return null;
        var value = r.GetString();
        materialized = true;
        return value?.Length <= maxChars ? value : null;
    }
    private static OpenHookBatch Invalid(bool materialized = false) => new(CallbackStatus.Invalid, [], BodyMaterialized: materialized);
}
