namespace MessageAssistant.Core;

public static class GroupDirectoryPresentation
{
    // Per-round freshness comes from the validated workflow, never from merely
    // having a persisted name or an old observation timestamp.
    public static string Describe(MonitorTarget target,bool observedThisRound,bool nameReadThisRound)
    {
        string source=observedThisRound?"本轮获取":"已保存缓存";
        string name=string.IsNullOrWhiteSpace(target.DisplayName)?"群名未取得":nameReadThisRound?"名称本轮取得":target.NameReadAt is{} at?$"名称上次取得 {at.ToLocalTime():MM-dd HH:mm}":"已有名称，获取时间未记录";
        return source+" · "+name;
    }
}
