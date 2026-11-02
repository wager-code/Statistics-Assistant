using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

// One app/receiver lifetime. Configuration changes invalidate old queued deliveries immediately.
public sealed class GroupMonitorPlan
{
    private readonly Guid session=Guid.NewGuid();
    private readonly long started;
    private readonly Dictionary<string,uint> epochs=new(StringComparer.Ordinal);
    private GroupMonitorSelection? current;
    private bool closed;
    private readonly bool includeDirect;
    public GroupMonitorPlan(DateTimeOffset started,bool includeDirect=false){this.includeDirect=includeDirect;this.started=started.ToUnixTimeSeconds();if(this.started<=0)throw new ArgumentException("启动时间无效。");}
    public GroupMonitorSelection Current=>current??throw new InvalidOperationException("尚未加载监控配置。");
    public GroupMonitorSelection Reconcile(IEnumerable<MonitorTarget> targets,bool autoReceive,DateTimeOffset now)
    {
        if(closed)throw new InvalidOperationException("接收会话已经关闭。");
        var all=targets.ToArray();foreach(var target in all)MonitorTarget.Validate(target);
        if(all.Select(x=>x.Key).Distinct(StringComparer.Ordinal).Count()!=all.Length)throw new ArgumentException("监控配置ID重复。");
        var enabled=all.Where(x=>autoReceive&&(x.Kind==ConversationKind.Group||includeDirect&&x.Kind==ConversationKind.Direct)&&x.IsEnabled&&x.Source!="Synthetic").OrderBy(x=>x.TargetId,StringComparer.Ordinal).ToArray();
        if(enabled.Length>64)throw new InvalidOperationException("当前接收组件最多同时监控64个群，请调整已开启群组。");
        var next=new List<GroupGrant>();
        foreach(var target in enabled){
            var old=current?.Groups.SingleOrDefault(x=>x.RoomId==target.TargetId);
            if(old!=null){next.Add(old);continue;}
            uint epoch=checked(epochs.GetValueOrDefault(target.TargetId)+1);
            long since=current is null?started:Math.Max(started,now.ToUnixTimeSeconds()+1);
            next.Add(new(target.TargetId,epoch,since){Kind=target.Kind});
        }
        if(current!=null&&current.Groups.SequenceEqual(next))return current;
        var result=new GroupMonitorSelection(session,started,current is null?1:checked(current.Revision+1),true,next.ToArray());result.Validate(current);
        foreach(var row in next)epochs[row.RoomId]=row.Epoch;
        return current=result;
    }
    public IdentityDecision Inspect(IdentityPreviewFrame frame,DateTimeOffset now)
    {
        if(closed||current is null||frame.Session!=session)return IdentityDecision.WrongSession;
        var grant=current.Groups.SingleOrDefault(x=>x.RoomId==frame.RoomId);
        if(grant is null)return IdentityDecision.NotSelected;
        if(frame.Epoch!=grant.Epoch)return IdentityDecision.StaleGrant;
        if(frame.ServerId==0||frame.ServerId>long.MaxValue||frame.SentUnix==0||(frame.HasBits&0x900)!=0x900)return IdentityDecision.MissingIdentity;
        if(frame.SentUnix<grant.SinceUnix)return IdentityDecision.Historical;
        if(frame.SentUnix>now.ToUnixTimeSeconds()+300)return IdentityDecision.FutureClock;
        return IdentityDecision.Candidate; // Durable duplicate detection belongs to the eventual transactional sink.
    }
    public void Close()=>closed=true;
}
