namespace MessageAssistant.Core;

// Application workflows depend on these ports, never on a window or SQLite.
public interface IGroupDirectoryData
{
    MonitorTarget[] MonitorTargets();
    MonitorTarget ObserveGroup(string room,string name,string source="ClientContactObservation");
    int ApplyGroupDirectory(IReadOnlyList<DirectoryGroup> groups,DateTimeOffset? observedAt);
    int MergeKnownGroupNames(IReadOnlyDictionary<string,string> names,DateTimeOffset? observedAt=null);
}
public interface IGroupReceptionData
{
    MonitorTarget[] MonitorTargets();
    bool AutoReceiveConfiguredGroups();
    void SaveAutoReceiveConfiguredGroups(bool enabled);
    NativeSubmitResult SubmitNative(NativeMessageInput input,NativeCaptureScope scope);
}
