using MessageAssistant.Core;
namespace MessageAssistant.Storage;
public sealed partial class MessageService
{
 public MessageRecord ReviewStructured(string id,int expectedRevision,string market,string play,NumberAmount[] items,string? note)
 {
  if(market is not("澳门" or "新澳门" or "香港" or "待确认")||play is not("特码" or "平码" or "平特" or "尾组" or "未注明"))throw new ArgumentException("请选择有效的彩种和玩法。");
  if(items is null||items.Length is <1 or >NumberAmountParser.MaxItems||note?.Length>1000)throw new ArgumentException("请输入1–500项有效号码金额及不超过1000字的备注。");
  var before=ReviewRecord(id,expectedRevision);
  var decision=new Recognition(play=="尾组"?"尾数组与单项金额":"号码与单项金额",RecognitionMethod.Manual,"人工逐项填写彩种、玩法及金额；原文保留。",[],items.ToArray(),[],market+"|"+play);
  if(!NumberAmountParser.HasValidTargets(decision)||items.Any(x=>x.Kind!=(play=="尾组"?TargetKind.TailGroup:TargetKind.Number)))throw new ArgumentException("号码或金额无效，请核对范围、类型及小数位。");
  var after=before with{Current=decision,ReviewStatus=ReviewStatus.Corrected,ReviewNote=note,ReviewedAt=DateTimeOffset.Now};
  return store.CommitReview(before,after,"Corrected",false);
 }
}
