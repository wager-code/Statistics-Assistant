using MessageAssistant.Core;

namespace MessageAssistant.Storage;

public sealed class GroupReceptionData(MessageStore store) : IGroupReceptionData
{
    private readonly MessageService messages=new(store);
    public MonitorTarget[] MonitorTargets()=>store.MonitorTargets();
    public bool AutoReceiveConfiguredGroups()=>store.AutoReceiveConfiguredGroups();
    public void SaveAutoReceiveConfiguredGroups(bool enabled)=>store.SaveAutoReceiveConfiguredGroups(enabled);
    public NativeSubmitResult SubmitNative(NativeMessageInput input,NativeCaptureScope scope)=>messages.SubmitNative(input,scope);
}
