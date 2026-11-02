namespace MessageAssistant.Core;

public sealed record AlertSettings(bool Enabled=true,bool QuietEnabled=false,int QuietStartMinute=1320,int QuietEndMinute=480)
{
    public void Validate(){if(QuietStartMinute is <0 or >1439||QuietEndMinute is <0 or >1439||QuietEnabled&&QuietStartMinute==QuietEndMinute)throw new ArgumentException("静音时间需为不同的有效时刻；跨午夜时间段受支持。");}
    public bool IsQuiet(DateTimeOffset local){Validate();int minute=local.Hour*60+local.Minute;return QuietEnabled&&(QuietStartMinute<QuietEndMinute?minute>=QuietStartMinute&&minute<QuietEndMinute:minute>=QuietStartMinute||minute<QuietEndMinute);}
}
public enum AlertDelivery { Pending, Sending, Submitted, Quiet, Disabled, Failed, Uncertain, Expired }
public sealed record AlertRecord(string Id,string MessageId,string[] RuleNames,DateTimeOffset At,AlertDelivery Delivery,string? ErrorCode=null)
{
    [System.Text.Json.Serialization.JsonIgnore] public string ClockText=>TimeZoneInfo.ConvertTime(At,OverviewTime.Zone).ToString("HH:mm");
    [System.Text.Json.Serialization.JsonIgnore] public string ShortStatus=>Delivery switch{AlertDelivery.Quiet=>"已静音",AlertDelivery.Disabled=>"已关闭",AlertDelivery.Submitted=>"已提交",AlertDelivery.Failed=>"失败",AlertDelivery.Sending=>"提交中",AlertDelivery.Pending=>"待提醒",_=>"未重放"};
    public string Heading=>string.Join("、",RuleNames);
    public string Detail=>$"{At.ToLocalTime():MM-dd HH:mm:ss} · "+(Delivery switch{AlertDelivery.Pending=>"等待提醒",AlertDelivery.Sending=>"提交中",AlertDelivery.Submitted=>"已提交Windows（展示取决于系统设置）",AlertDelivery.Quiet=>"静音时段，已记录",AlertDelivery.Disabled=>"提醒已关闭，已记录",AlertDelivery.Failed=>"提交失败 · "+ErrorCode,AlertDelivery.Uncertain=>"上次中断，未自动重发",_=>"已过期，未重放"});
}
public static class AlertPolicy
{
    public static bool ScopeMatches(KeywordRule rule,string group,string? targetId)=>string.IsNullOrWhiteSpace(rule.GroupScope)||string.Equals(TextIdentity.Normalize(rule.GroupScope),TextIdentity.Normalize(targetId??""),StringComparison.Ordinal)||string.Equals(TextIdentity.Normalize(rule.GroupScope),TextIdentity.Normalize(group),StringComparison.Ordinal);
    public static AlertRecord? Create(MessageRecord message,IEnumerable<KeywordRule> rules,AlertSettings settings,DateTimeOffset now)
    {
        settings.Validate();
        if(message.Origin is not (MessageOrigin.WeChatGroup or MessageOrigin.WeChatPrivate)||message.NativeIdentity is null||message.ExcludedFromReports)return null;
        string normalized=TextIdentity.Normalize(message.RecognitionText);
        var matches=rules.Where(r=>r.Enabled&&r.AlertEnabled&&ScopeMatches(r,message.GroupName,message.NativeIdentity.RoomId)&&r.Keywords.Any(k=>!string.IsNullOrWhiteSpace(k)&&normalized.Contains(TextIdentity.Normalize(k),StringComparison.OrdinalIgnoreCase))).ToArray();
        if(matches.Length==0)return null;
        return new(Guid.NewGuid().ToString("N"),message.Id,matches.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Take(30).ToArray(),now,!settings.Enabled?AlertDelivery.Disabled:settings.IsQuiet(now.ToLocalTime())?AlertDelivery.Quiet:AlertDelivery.Pending);
    }
}
public interface IAlertData
{
    AlertRecord? ClaimAlert(DateTimeOffset since,DateTimeOffset now);
    void FinishAlert(string id,AlertDelivery result,string? error=null);
    void SuppressPendingAlerts(AlertDelivery reason);
}
public interface IDesktopAlertSink {Task ShowAsync(CancellationToken token);}
