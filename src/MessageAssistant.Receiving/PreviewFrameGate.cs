using System.Text.Json;

namespace MessageAssistant.Receiving;

public static class PreviewFrameGate
{
    // Called only for the fingerprint-checked owned child pipe, never a file/import source.
    public static ReceiptResult Accept(JsonElement value,ReceiveSession session,ReceiveLease? current)
    {
        if(current is null||current.Origin!=ReceiptOrigin.NativeResearch||!session.IsCurrent(current))return new(ReceiptDecision.NotAuthorized);
        // Validate route/epoch before touching the body field, including its Base64 decoder.
        if(value.GetProperty("RoomId").GetString()!=current.RoomId||current.RoomId!=TargetPreviewProfile.RoomId)return new(ReceiptDecision.WrongRoom);
        if(value.GetProperty("Epoch").GetUInt32()!=current.Epoch)return new(ReceiptDecision.NotAuthorized);
        ulong sequence=value.GetProperty("Sequence").GetUInt64();
        string encoded=value.GetProperty("RawBase64").GetString()??"";
        if(encoded.Length>5460)return new(ReceiptDecision.Invalid);
        byte[] bytes;
        try{bytes=Convert.FromBase64String(encoded);}catch(FormatException){return new(ReceiptDecision.Invalid);}
        var at=value.GetProperty("ObservedAt").GetDateTimeOffset();
        return session.Accept(current,sequence,current.RoomId,bytes,at);
    }
}
