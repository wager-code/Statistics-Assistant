using System.Buffers.Binary;
using System.Text;
using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

// Persisted switches are converted to an explicit current-session whitelist by the parent.
// This packet cannot grant accounting eligibility or write a message.
public sealed record GroupMonitorSelection(Guid Session,long StartedUnix,uint Revision,bool CaptureBodies,GroupGrant[] Groups)
{
    public void Validate(GroupMonitorSelection? previous=null)
    {
        if(Session==Guid.Empty||StartedUnix<=0||Revision==0||Groups is null||Groups.Length>64)throw new InvalidDataException("群监控授权包无效。");
        if(Groups.Select(x=>x.RoomId).Distinct(StringComparer.Ordinal).Count()!=Groups.Length)throw new InvalidDataException("群白名单含重复ID。");
        foreach(var group in Groups){MonitorTarget.Validate(new(group.Kind,group.RoomId,""));if(group.Epoch==0||group.SinceUnix<StartedUnix)throw new InvalidDataException("会话授权起点或代次无效。");}
        if(previous!=null){
            if(Session!=previous.Session||StartedUnix!=previous.StartedUnix||CaptureBodies!=previous.CaptureBodies||Revision<=previous.Revision)throw new InvalidDataException("群监控会话或修订不一致。");
            foreach(var group in Groups){var old=previous.Groups.SingleOrDefault(x=>x.RoomId==group.RoomId);if(old!=null&&(old.Kind!=group.Kind||group.Epoch<old.Epoch||group.SinceUnix<old.SinceUnix||(group.Epoch==old.Epoch&&group.SinceUnix!=old.SinceUnix)))throw new InvalidDataException("会话类型和授权不能回退或混用。");}
        }
    }
    public byte[] EncodeNative()
    {
        Validate();var bytes=new byte[17440];BinaryPrimitives.WriteUInt32LittleEndian(bytes,0x57585231);BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4),Groups.Any(x=>x.Kind==ConversationKind.Direct)?2u:1u);BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8),(uint)Groups.Length);BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12),Revision);Session.ToByteArray().CopyTo(bytes,16);
        for(int n=0;n<Groups.Length;n++){int at=32+n*272;var row=Groups[n];Encoding.ASCII.GetBytes(row.RoomId).CopyTo(bytes,at);BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at+256),row.Epoch);BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at+260),(uint)row.Kind);BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(at+264),(ulong)row.SinceUnix);}return bytes;
    }
}
public sealed class GroupSelectionTracker
{
    private readonly Dictionary<string,uint> epochs=new(StringComparer.Ordinal);
    public GroupMonitorSelection? Current {get;private set;}
    public void Apply(GroupMonitorSelection next)
    {
        next.Validate(Current);
        foreach(var row in next.Groups)if(epochs.TryGetValue(row.RoomId,out uint epoch)&&Current?.Groups.All(x=>x.RoomId!=row.RoomId)==true&&row.Epoch<=epoch)throw new InvalidDataException("重新开启群时必须更换授权代次。");
        foreach(var row in next.Groups)epochs[row.RoomId]=row.Epoch;
        Current=next;
    }
}
