using MessageAssistant.Receiving;
using MessageAssistant.Storage;

namespace MessageAssistant;

// The only place where UI startup chooses concrete workflow implementations.
internal static class MonitoringComposition
{
    public static GroupReceptionController CreateReception(MessageStore store,bool enabled,Func<bool>? accountGrant=null,IWeChatProcessLocator? clients=null)=>
        new(new GroupReceptionData(store),clients??new WeChatProcessLocator(),new NativeGroupReceiverTransport(Path.Combine(AppContext.BaseDirectory,"group-receiver")),enabled,grantIsCurrent:accountGrant);
    public static GroupDirectoryCoordinator CreateDirectory(MessageStore store,Func<bool>? accountGrant=null,IWeChatProcessLocator? clients=null)=>new(store,clients??new WeChatProcessLocator(),account:store.BoundAccount){
        GrantIsCurrent=accountGrant??(()=>true),
        ReadDirectory=(pid,recent,row,status,token)=>GroupDirectoryRunner.RunAsync(AppContext.BaseDirectory,pid,row,status,token,recent,enumerateGroups:recent),
        ReadNames=(pid,groups,token)=>GroupDirectoryRunner.ReadKnownNamesAsync(AppContext.BaseDirectory,pid,groups,token)
    };
}
