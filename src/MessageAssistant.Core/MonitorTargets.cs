namespace MessageAssistant.Core;

public enum ConversationKind { Group, Direct }
public enum MonitorPreference { Closed, Enabled, Paused }
public sealed record MonitorTarget(ConversationKind Kind,string TargetId,string DisplayName,MonitorPreference Preference=MonitorPreference.Closed,string Source="Manual",int Revision=0)
{
    public string? LocalAlias {get;init;}
    public string? NameSource {get;init;}
    public DateTimeOffset? DirectorySeenAt {get;init;}
    public DateTimeOffset? NameReadAt {get;init;}
    public string Key=>$"{Kind}:{TargetId}";
    public bool IsEnabled=>Preference==MonitorPreference.Enabled;
    public string Heading=>!string.IsNullOrWhiteSpace(LocalAlias)?LocalAlias:!string.IsNullOrWhiteSpace(DisplayName)?DisplayName:Kind==ConversationKind.Group?"群名未获取":"未备注的私聊用户";
    public string Detail=>$"{TargetId} · {(Preference==MonitorPreference.Enabled?"配置已开启":Preference==MonitorPreference.Paused?"配置已暂停":"配置已关闭")} · {(Source=="LoginSessionIds"?"最近会话ID":Source=="ClientContactObservation"?"联系人缓存":Source=="Synthetic"?"合成数据":"手动配置")}";
    // Saved intent never claims a receiver is active. Each live connection needs its own consent/session.
    public string ReceptionStatus=>Preference==MonitorPreference.Enabled?"等待本次接收验证；保存开关不等于正在采集":"不采集";
    public static void Validate(MonitorTarget target)
    {
        if(!Enum.IsDefined(target.Kind)||!Enum.IsDefined(target.Preference))throw new ArgumentException("会话类型或开关无效。");
        if(target.DisplayName is null||target.Source is null||target.TargetId is null||target.DisplayName.Length>511||target.Source.Length>80||target.LocalAlias?.Length>100||target.NameSource?.Length>80||target.Revision<0)throw new ArgumentException("群组/用户配置字段超出范围。");
        if(target.DirectorySeenAt<=DateTimeOffset.UnixEpoch||target.NameReadAt<=DateTimeOffset.UnixEpoch)throw new ArgumentException("群目录获取时间无效。");
        string id=target.TargetId;
        if(id.Length is 0 or >255)throw new ArgumentException("请输入可核对的实际ID。");
        string local=target.Kind==ConversationKind.Group&&id.EndsWith("@chatroom",StringComparison.Ordinal)?id[..^9]:id;
        if(local.Length==0||local.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'&&c!='-')||(target.Kind==ConversationKind.Group&&!id.EndsWith("@chatroom",StringComparison.Ordinal)))
            throw new ArgumentException(target.Kind==ConversationKind.Group?"群ID需以@chatroom结尾。":"私聊请填写实际用户ID，不使用昵称或群ID。");
    }
    public bool Matches(ConversationKind observedKind,string observedTarget,bool currentSessionAuthorized)=>
        currentSessionAuthorized&&IsEnabled&&Kind==observedKind&&string.Equals(TargetId,observedTarget,StringComparison.Ordinal);
}

// Presentation-only selection: never changes saved grants, order or revisions.
public enum MonitorListState { All, Enabled, Disabled }
public static class MonitorTargetList
{
    public static MonitorTarget[] Filter(IEnumerable<MonitorTarget> targets,ConversationKind kind,string? query,MonitorListState state=MonitorListState.All)
    {
        if(!Enum.IsDefined(kind)||!Enum.IsDefined(state))throw new ArgumentException("名单筛选条件无效。");
        string term=(query??"").Trim();
        return targets.Where(x=>x.Kind==kind && (state==MonitorListState.All || (state==MonitorListState.Enabled?x.IsEnabled:!x.IsEnabled))
            && (term.Length==0 || x.TargetId.Contains(term,StringComparison.OrdinalIgnoreCase) || x.DisplayName.Contains(term,StringComparison.OrdinalIgnoreCase)
                || (x.LocalAlias?.Contains(term,StringComparison.OrdinalIgnoreCase)??false))).ToArray();
    }
}
