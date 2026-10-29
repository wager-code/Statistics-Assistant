namespace MessageAssistant.Receiving;
// Metadata-only candidate checks. This class does not mark an identity schema verified,
// write messages, or grant accounting eligibility.
public sealed record MessageIdentityCandidate(Guid Session,string RoomId,uint Epoch,ulong ServerId,uint SentUnix,uint HasBits);
public enum IdentityDecision { Candidate,Duplicate,WrongSession,NotSelected,StaleGrant,MissingIdentity,Historical,FutureClock }
public sealed class NativeIdentityPolicy(Guid session)
{
 private readonly Dictionary<string,GroupGrant> grants=new(StringComparer.Ordinal);
 private readonly HashSet<(string,ulong)> seen=[];
 public void ReplaceGrants(IEnumerable<GroupGrant> selected){var rows=selected.ToArray();if(rows.Length>64||rows.Any(x=>x.Epoch==0||x.SinceUnix<=0||!x.RoomId.EndsWith("@chatroom",StringComparison.Ordinal))||rows.Select(x=>x.RoomId).Distinct(StringComparer.Ordinal).Count()!=rows.Length)throw new ArgumentException("群授权元数据无效。");grants.Clear();foreach(var row in rows)grants.Add(row.RoomId,row);}
 public IdentityDecision Inspect(MessageIdentityCandidate item,long nowUnix)
 {
  if(item.Session!=session)return IdentityDecision.WrongSession;
  if(!grants.TryGetValue(item.RoomId,out var grant))return IdentityDecision.NotSelected;
  if(item.Epoch!=grant.Epoch)return IdentityDecision.StaleGrant;
  if((item.HasBits&0x900)!=0x900||item.ServerId==0||item.ServerId>long.MaxValue||item.SentUnix==0)return IdentityDecision.MissingIdentity;
  if(item.SentUnix<grant.SinceUnix)return IdentityDecision.Historical;
  if(item.SentUnix>nowUnix+300)return IdentityDecision.FutureClock;
  return seen.Add((item.RoomId,item.ServerId))?IdentityDecision.Candidate:IdentityDecision.Duplicate;
 }
}
