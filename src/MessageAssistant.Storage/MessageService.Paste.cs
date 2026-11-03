using System.Text.Json;
using MessageAssistant.Core;
namespace MessageAssistant.Storage;

public sealed record PasteDraft(string Token,string Group,string Raw,bool ByLine,string Configuration,IReadOnlyList<BatchPreview> Rows){public string? SessionId {get;init;}}
public sealed partial class MessageService
{
 public PasteDraft PreviewPaste(string raw,string group,bool byLine,string? sessionId=null)
 {
  if(raw.Length>NumberAmountParser.MaxInputLength)throw new ArgumentException("每批最多32768字符，请拆分粘贴。");
  if(sessionId!=null)group=(store.ManualSessions().SingleOrDefault(x=>x.Id==sessionId)??throw new InvalidOperationException("会话不存在，请重新选择。")).Name;
  group=group.Trim();if(group.Length is 0 or >100)throw new ArgumentException("请先选择或创建当前会话。");
  var config=store.ParsingConfiguration();
  var lines=byLine?SplitLines(raw):string.IsNullOrWhiteSpace(raw)?throw new ArgumentException("请粘贴下注内容。"):new[]{(Number:1,Text:raw)};
  return new(Guid.NewGuid().ToString("N"),group,raw,byLine,JsonSerializer.Serialize(config),lines.Select(x=>new BatchPreview(x.Number,x.Text,PastedBetParser.Parse(x.Text,config))).ToArray()){SessionId=sessionId};
 }
 public bool PreviouslyPasted(PasteDraft draft){var session=draft.SessionId is null?null:store.ManualSessions().SingleOrDefault(x=>x.Id==draft.SessionId);return draft.Rows.Any(x=>store.HasManualText(draft.Group,x.RawText,session?.Scope));}
 public IReadOnlyList<SubmitResult> CommitPaste(PasteDraft draft)
 {
  if(!Guid.TryParseExact(draft.Token,"N",out _))throw new ArgumentException("无效的预览批次。");
  var current=PreviewPaste(draft.Raw,draft.Group,draft.ByLine,draft.SessionId);
  if(current.Group!=draft.Group||current.Configuration!=draft.Configuration||JsonSerializer.Serialize(current.Rows)!=JsonSerializer.Serialize(draft.Rows))throw new InvalidOperationException("会话、内容或规则已变化，请重新预览后确认。");
  var now=DateTimeOffset.Now;
  return store.AddBatch(draft.Rows.Select((row,index)=>new MessageRecord(Guid.NewGuid().ToString("N"),TextIdentity.Fingerprint(draft.SessionId??draft.Group,draft.Token+":"+index,MessageOrigin.ManualInput),draft.Group,row.RawText,MessageOrigin.ManualInput,now,row.Result,row.Result){ManualSessionId=draft.SessionId}).ToArray());
 }
}
