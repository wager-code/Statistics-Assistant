using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MessageAssistant.Core;

public sealed record NativeCaptureScope(Guid Session,string RoomId,uint Epoch,long SinceUnix){public ConversationKind Kind {get;init;}}
public sealed record NativeMessageInput(Guid Session,string RoomId,uint Epoch,ulong ServerId,uint SentUnix,uint HasBits,string RawText,DateTimeOffset ObservedAt){public ConversationKind Kind {get;init;}}
public sealed record NativeMessageIdentity(string RoomId,string ServerId,DateTimeOffset SentAt,DateTimeOffset ObservedAt,Guid Session,uint Epoch){public ConversationKind Kind {get;init;}}
public enum NativeSubmitDecision { Added,Duplicate,DeletedReplay,NotAuthorized }
public sealed record NativeSubmitResult(NativeSubmitDecision Decision,MessageRecord? Message=null);
public static class NativeMessageChecks
{
    public static void Validate(NativeMessageInput input,NativeCaptureScope scope)
    {
        MonitorTarget.Validate(new(input.Kind,input.RoomId,""));
        if(input.Kind!=scope.Kind||scope.Session==Guid.Empty||input.Session!=scope.Session||input.RoomId!=scope.RoomId||scope.Epoch==0||input.Epoch!=scope.Epoch||scope.SinceUnix<=0)
            throw new InvalidDataException("群消息授权会话或代次不一致。");
        if(input.ServerId==0||input.ServerId>long.MaxValue||(input.HasBits&0x900)!=0x900||input.SentUnix<scope.SinceUnix||input.SentUnix>input.ObservedAt.ToUnixTimeSeconds()+300)
            throw new InvalidDataException("群消息身份或新消息起点校验失败。");
        if(input.RawText is null||input.RawText.Length==0||input.RawText.Contains('\0')||new UTF8Encoding(false,true).GetByteCount(input.RawText)>4095)
            throw new InvalidDataException("群消息正文无效。");
    }
    public static string Fingerprint(string room,ulong serverId,ConversationKind kind=ConversationKind.Group)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((kind==ConversationKind.Group?"WeChatGroup\0":"WeChatPrivate\0")+room+"\0"+serverId.ToString(CultureInfo.InvariantCulture))));
}
public static class SourceTextView
{
    public static (string Text,string? Sender) ForWeChat(string raw)
    {
        int newline=raw.IndexOf('\n');
        if(newline is >1 and <=258){string prefix=raw[..newline].TrimEnd('\r');if(prefix.EndsWith(':')&&prefix.Length>1){string sender=prefix[..^1];if(sender.Length<=256&&sender.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'||c=='-'))return(raw[(newline+1)..],sender);}}
        return(raw,null);
    }
}
