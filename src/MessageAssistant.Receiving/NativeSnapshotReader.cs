using System.Buffers.Binary;
using System.Text;

namespace MessageAssistant.Receiving;

// Matches ReceiverApi.h, x64 ABI v1. Files are accepted only as explicit synthetic fixtures.
// Real remote-memory transport must independently verify process/profile/session identity and stable slot guards.
public static class NativeSnapshotReader
{
    public const int Size=149160;
    private const int ConfigOffset=112,SlotsOffset=9128,SlotSize=4376;
    public static ReceiptResult[] ReadSyntheticFixture(ReadOnlySpan<byte> snapshot,ReceiveSession session,ReceiveLease lease,DateTimeOffset observedAt)
    {
        if (snapshot.Length!=Size || U32(snapshot,0)!=0x57585231 || U32(snapshot,4)!=1 || U32(snapshot,108)!=1 ||
            U32(snapshot,ConfigOffset)!=0x57585231 || U32(snapshot,ConfigOffset+4)!=1 || lease.Origin!=ReceiptOrigin.SyntheticNativeLab)
            throw new InvalidDataException("只接受本项目明确标记的原生合成快照；这不能导入为真实微信来源。");
        ulong published=U64(snapshot,64);
        if(published>long.MaxValue) throw new InvalidDataException("观察序号超出支持范围。");
        ulong first=published>32 ? published-31 : 1;
        var result=new List<ReceiptResult>();
        for(ulong sequence=first;sequence<=published;sequence++) {
            int offset=SlotsOffset+checked((int)((sequence-1)%32))*SlotSize;
            if(U64(snapshot,offset)!=sequence) throw new InvalidDataException("原生快照槽位不一致。");
            uint length=U32(snapshot,offset+20);
            if(length is 0 or >4095) throw new InvalidDataException("原生文本长度无效。");
            string room=ReadAscii(snapshot.Slice(offset+24,256));
            result.Add(session.Accept(lease,sequence,room,snapshot.Slice(offset+280,checked((int)length)),observedAt));
        }
        return result.ToArray();
    }
    private static uint U32(ReadOnlySpan<byte> bytes,int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset,4));
    private static ulong U64(ReadOnlySpan<byte> bytes,int offset)=>BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset,8));
    private static string ReadAscii(ReadOnlySpan<byte> bytes) {
        int end=bytes.IndexOf((byte)0);
        if(end<0 || bytes[..end].ContainsAnyInRange((byte)128,byte.MaxValue)) throw new InvalidDataException("群ID编码无效。");
        return Encoding.ASCII.GetString(bytes[..end]);
    }
}
