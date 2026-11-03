using System.Globalization;
namespace MessageAssistant.Core;

public static class AmountReportExport
{
 public static byte[] Workbook(RecordAuditSnapshot snapshot)
 {
  RecordAuditExport.Validate(snapshot);
  if(snapshot.Selection!=AuditSelection.All)throw new InvalidOperationException("金额统计导出必须使用范围内全部记录，不能仅导出某个复核状态。");
  var board=new NumberBoardAccumulator(snapshot.Filter);foreach(var record in snapshot.Records)board.Add(record);var amounts=board.Finish();
  var counted=snapshot.Records.Where(x=>NumberBoardPolicy.ExclusionReason(x) is null).ToArray();
  var omitted=snapshot.Records.Where(x=>NumberBoardPolicy.ExclusionReason(x) is not null).ToArray();
  object?[][] scope=[
   ["项目","内容"],["统计范围",snapshot.Filter.Label],["起止时间",snapshot.Filter.Window is null?"全部时间":OverviewTime.Describe(snapshot.Filter.Window)],
   ["群组筛选",snapshot.Filter.SessionName??ConversationFilter.Display(snapshot.Filter.Group)],["彩种",snapshot.Filter.Market.Length==0?"全部":snapshot.Filter.Market],["玩法",snapshot.Filter.Play.Length==0?"全部":snapshot.Filter.Play],["搜索",snapshot.Filter.Query],["包含演示数据",snapshot.Filter.IncludeSynthetic?"是":"否"],["快照时间",At(snapshot.GeneratedAt)],
   ["范围消息数",snapshot.Records.Count],["计入金额消息数",amounts.IncludedMessages],["未计入金额消息数",amounts.ExcludedMessages],
   ["号码金额",amounts.NumberAmount],["尾组金额（不展开）",amounts.TailAmount],["合计金额",amounts.CombinedAmount],
   ["说明","使用当前有效字段。自动计入不等于人工复核；无法明确识别、未复核重复号码和已排除记录不累计。"],
   ["说明","所有工作表来自同一固定快照；后到或修改的消息需重新导出。发送者只作未核验线索。原文分段按列顺序拼接。"]];
  var numberRows=new[]{new object?[]{"号码","累计金额（元）"}}.Concat(amounts.Numbers.Select(x=>new object?[]{x.Number,x.Amount})).Append(["合计",amounts.NumberAmount]);
  var tailRows=new[]{new object?[]{"尾数组","累计金额（元）"}}.Concat(amounts.Tails.Select(x=>new object?[]{x.Number+"尾",x.Amount})).Append(["合计",amounts.TailAmount]);
  return SpreadsheetWorkbook.Write(("范围与说明",scope),("号码汇总",numberRows),("尾组汇总",tailRows),("群组汇总",Groups(snapshot.Records)),("逐项明细",Details(counted)),("待处理与排除",Omitted(omitted)));
 }
 private static string At(DateTimeOffset at)=>TimeZoneInfo.ConvertTime(at,OverviewTime.Zone).ToString("yyyy-MM-dd HH:mm:ss zzz",CultureInfo.InvariantCulture);
 private static IEnumerable<object?[]> Groups(IEnumerable<MessageRecord> records)
 {
  yield return ["会话名称","会话ID","类型","消息数","计入消息数","未计入消息数","号码金额","尾组金额","合计金额"];
  foreach(var group in records.GroupBy(x=>(x.NativeIdentity?.Kind,x.NativeIdentity?.RoomId??x.GroupName))){var valid=group.Where(x=>NumberBoardPolicy.ExclusionReason(x) is null).ToArray();decimal numbers=valid.SelectMany(x=>x.Current.Items).Where(x=>x.Kind==TargetKind.Number).Sum(x=>x.Amount),tails=valid.SelectMany(x=>x.Current.Items).Where(x=>x.Kind==TargetKind.TailGroup).Sum(x=>x.Amount);yield return [group.First().GroupName,group.First().NativeIdentity?.RoomId??"未提供",group.Key.Kind==ConversationKind.Direct?"私聊":group.Key.Kind==ConversationKind.Group?"群聊":"手动/导入/演示分组",group.Count(),valid.Length,group.Count()-valid.Length,numbers,tails,numbers+tails];}
 }
 private static string[] Raw(MessageRecord record)=>RecordAuditExport.Split(RecordAuditExport.XmlSafe(record.RawText));
 private static IEnumerable<object?[]> Details(MessageRecord[] records)
 {
  int chunks=Math.Max(1,records.Select(x=>Raw(x).Length).DefaultIfEmpty(1).Max());
  yield return new object?[]{"时间","会话名称","会话ID","来源","记录ID","来源消息ID","类型","号码或尾数组","单项金额（元）","复核状态"}.Concat(Enumerable.Range(1,chunks).Select(i=>(object?)("原文分段"+i))).Concat(new object?[]{"彩种","玩法","生肖表版本"}).ToArray();
  foreach(var record in records){var raw=Raw(record);foreach(var item in record.Current.Items)yield return new object?[]{At(record.CreatedAt),record.GroupName,record.NativeIdentity?.RoomId??"未提供",record.OriginLabel,record.Id,record.NativeIdentity?.ServerId??"未提供",item.Kind==TargetKind.Number?"号码":"尾组（不展开）",item.Number,item.Amount,record.ReviewLabel}.Concat(Enumerable.Range(0,chunks).Select(i=>(object?)(i<raw.Length?raw[i]:""))).Concat(new object?[]{MessageClassification.Market(record.Current),MessageClassification.Play(record.Current),record.Current.ZodiacTableVersion??""}).ToArray();}
 }
 private static IEnumerable<object?[]> Omitted(MessageRecord[] records)
 {
  int chunks=Math.Max(1,records.Select(x=>Raw(x).Length).DefaultIfEmpty(1).Max());
  yield return new object?[]{"时间","会话名称","会话ID","来源","记录ID","未计入原因","复核状态"}.Concat(Enumerable.Range(1,chunks).Select(i=>(object?)("原文分段"+i))).Concat(new object?[]{"彩种","玩法"}).ToArray();
  foreach(var record in records){var raw=Raw(record);yield return new object?[]{At(record.CreatedAt),record.GroupName,record.NativeIdentity?.RoomId??"未提供",record.OriginLabel,record.Id,NumberBoardPolicy.ExclusionReason(record),record.ReviewLabel}.Concat(Enumerable.Range(0,chunks).Select(i=>(object?)(i<raw.Length?raw[i]:""))).Concat(new object?[]{MessageClassification.Market(record.Current),MessageClassification.Play(record.Current)}).ToArray();}
 }
}
