namespace MessageAssistant.Receiving;
public sealed record GroupGrant(string RoomId,uint Epoch,long SinceUnix){public MessageAssistant.Core.ConversationKind Kind {get;init;}}
