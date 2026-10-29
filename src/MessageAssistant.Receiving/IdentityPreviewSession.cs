using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

// Research-only, in-memory body/identity pairing. No storage or accounting permission.
public sealed record IdentityPreviewFrame(Guid Session, ulong Sequence, string RoomId, uint Epoch,
    ulong ServerId, uint SentUnix, uint HasBits, string RawText);
public sealed record IdentityPreviewObservation(IdentityPreviewFrame Frame, DateTimeOffset ObservedAt, Recognition Result)
{
    public string Heading => Result.IsRecognized ? "已识别 · " + Result.Summary : "未归类";
    public string Metadata => $"ID {Frame.ServerId} · 消息时间 {DateTimeOffset.FromUnixTimeSeconds(Frame.SentUnix).ToOffset(TimeSpan.FromHours(8)):MM-dd HH:mm:ss} · 观察 {ObservedAt.ToOffset(TimeSpan.FromHours(8)):HH:mm:ss} · 序号 {Frame.Sequence}";
    public string RawText => Frame.RawText;
    public string Fields => Result.Items.Length == 0 ? Result.Evidence : string.Join("；",Result.Items.Select(x=>x.Display));
}
public sealed class IdentityPreviewSession
{
    public const int Capacity = 2000;
    private readonly Guid session;
    private readonly string room;
    private readonly long since;
    private readonly Dictionary<ulong,IdentityPreviewObservation> observations=[];
    private readonly Dictionary<ulong,IdentityPreviewFrame> sequences=[];
    private ulong lastSequence;
    private bool active=true;
    public int Duplicates { get; private set; }
    public int Historical { get; private set; }
    public IdentityPreviewSession(Guid session,string room,long since)
    {
        if(session==Guid.Empty||room!=TargetPreviewProfile.RoomId||since<=0)throw new ArgumentException("测试群身份或起点无效。");
        this.session=session;this.room=room;this.since=since;
    }
    public IdentityPreviewObservation[] Snapshot()=>observations.Values.OrderByDescending(x=>x.Frame.Sequence).ToArray();
    public void Stop()=>active=false;
    public IdentityDecision Accept(IdentityPreviewFrame frame,DateTimeOffset now)
    {
        if(!active||frame.Session!=session)return IdentityDecision.WrongSession;
        if(frame.RoomId!=room)return IdentityDecision.NotSelected;
        if(frame.Epoch!=1)return IdentityDecision.StaleGrant;
        if((frame.HasBits&0x900)!=0x900||frame.ServerId==0||frame.ServerId>long.MaxValue||frame.SentUnix==0)return IdentityDecision.MissingIdentity;
        if(frame.SentUnix<since){Historical++;return IdentityDecision.Historical;}
        if(frame.SentUnix>now.ToUnixTimeSeconds()+300)return IdentityDecision.FutureClock;
        if(frame.Sequence==0||frame.RawText is null||frame.RawText.Length==0||frame.RawText.Contains('\0')||System.Text.Encoding.UTF8.GetByteCount(frame.RawText)>4095)
            throw new InvalidDataException("正文或序号无效，已停止本轮验收。");
        if(sequences.TryGetValue(frame.Sequence,out var previous)){
            if(previous!=frame)throw new InvalidDataException("同一观察序号对应不同内容，已停止验收。");
            Duplicates++;return IdentityDecision.Duplicate;
        }
        if(frame.Sequence!=lastSequence+1)throw new InvalidDataException("观察缓冲区存在序号缺口，不能确认完整接收。");
        if(sequences.Count>=Capacity)throw new InvalidDataException("本轮内存验收容量已满。");
        if(observations.TryGetValue(frame.ServerId,out var prior)){
            if(prior.Frame.RawText!=frame.RawText||prior.Frame.SentUnix!=frame.SentUnix)
                throw new InvalidDataException("同一消息ID对应不同正文或时间，已停止验收。");
            sequences.Add(frame.Sequence,frame);lastSequence=frame.Sequence;Duplicates++;return IdentityDecision.Duplicate;
        }
        var view=ReceiveSession.TextView(frame.RawText);
        var recognized=NumberAmountParser.Parse(view.Text);
        observations.Add(frame.ServerId,new(frame,now,recognized));sequences.Add(frame.Sequence,frame);lastSequence=frame.Sequence;
        return IdentityDecision.Candidate;
    }
}
