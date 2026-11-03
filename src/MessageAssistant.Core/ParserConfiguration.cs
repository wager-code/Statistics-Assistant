namespace MessageAssistant.Core;

public sealed record ParserConfiguration(string[] MacauAliases,string[] NewMacauAliases,bool Each=true,bool Slash=true,bool Buy=true,bool Tails=true,bool Mi=true)
{
 public string? ZodiacTableVersion {get;init;}
 // Separate current manual aliases from the legacy Macau configuration. Old saved
 // configurations keep their custom aliases without rewriting historical results.
 public string[]? PastedNewMacauAliases {get;init;}
 public string[] HongKongAliases {get;init;}=["香港"];
 [System.Text.Json.Serialization.JsonIgnore]
 public string[] CurrentNewMacauAliases=>PastedNewMacauAliases??(NewMacauAliases??[]).Concat(MacauAliases??[]).Distinct(StringComparer.Ordinal).ToArray();
 public static ParserConfiguration Default=>new(["澳门","奥门","门"],["新澳门","新奥","新澳"]);
 public void Validate()
 {
  if(ZodiacTableVersion is not(null or "2026-horse"))throw new ArgumentException("请选择受支持的生肖号码表，不能自动推定历史年份。");
  foreach(var list in new[]{MacauAliases,NewMacauAliases,CurrentNewMacauAliases,HongKongAliases})
   if(list is null||list.Length is <1 or >24||list.Any(x=>string.IsNullOrWhiteSpace(x)||x.Length>16||x.Any(c=>!char.IsLetter(c)))||list.Distinct(StringComparer.Ordinal).Count()!=list.Length)throw new ArgumentException("别名需为1–16个文字，每个彩种1–24项，不能重复。");
  if(MacauAliases.Intersect(NewMacauAliases,StringComparer.Ordinal).Any())throw new ArgumentException("两个彩种不能使用相同别名。");
  if(CurrentNewMacauAliases.Intersect(HongKongAliases,StringComparer.Ordinal).Any())throw new ArgumentException("新澳门与香港不能使用相同别名。");
 }
}

// Stable tags are carried in the existing persisted SourceLabel; raw text is never rewritten.
public static class MessageClassification
{
 public static string Market(Recognition value)
 {
  string tag=value.SourceLabel??"";
  if(tag.StartsWith("新澳门|",StringComparison.Ordinal))return "新澳门";
  if(tag.StartsWith("香港|",StringComparison.Ordinal))return "香港";
  if(tag.StartsWith("澳门|",StringComparison.Ordinal)||tag is "门" or "门特")return "澳门";
  // Legacy numeric records have no market tag. Apply the same default as new
  // recognition without rewriting their original result or review history.
  if(!tag.Contains('|')&&value.IsRecognized&&value.Items.Length>0&&NumberAmountParser.HasValidTargets(value))return "澳门";
  return "待确认";
 }
 private static bool DefaultPlain(Recognition value)=>value.IsRecognized&&value.Items.Length>0&&value.Items.All(x=>x.Kind==TargetKind.Number)&&NumberAmountParser.HasValidTargets(value)&&value.SourceLabel?.StartsWith("待确认|",StringComparison.Ordinal)!=true;
 public static string Play(Recognition value)
 {
  string play=value.SourceLabel?.Split('|') is{Length:2} parts?parts[1]:value.Items.Length>0&&value.Items.All(x=>x.Kind==TargetKind.TailGroup)?"尾组":value.SourceLabel=="平特"?"平特":value.SourceLabel=="门特"?"特码":value.SourceLabel=="门"?"平码":"未注明";
  // User-confirmed default also projects existing unspecified numeric records.
  // Do not rewrite their initial recognition, payload, revisions or audit history.
  return play=="未注明"&&DefaultPlain(value)?"平码":play;
 }
 public static bool Matches(MessageRecord record,OverviewFilter filter)=>(filter.Market.Length==0||Market(record.Current)==filter.Market)&&(filter.Play.Length==0||Play(record.Current)==filter.Play);
 public static Recognition Parse(string raw,ParserConfiguration config)
 {
  config.Validate();
  if(string.IsNullOrWhiteSpace(raw)||raw.Length>NumberAmountParser.MaxInputLength)return NumberAmountParser.Parse(raw);
  var parts=raw.Replace("\r\n","\n").Split(['\n',';','；'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
  if(parts.Length>100)return Recognition.Unknown("消息段落过多，请人工核对。");
  Recognition Part(string part,bool atomic=false)
  {
   string body=part.Trim(),market="",play="未注明";
   foreach(var alias in config.NewMacauAliases.Select(x=>(Alias:x,Market:"新澳门")).Concat(config.MacauAliases.Select(x=>(Alias:x,Market:"澳门"))).OrderByDescending(x=>x.Alias.Length))
   {
    if(!body.StartsWith(alias.Alias,StringComparison.Ordinal))continue;
    string rest=body[alias.Alias.Length..].TrimStart(' ',',','，',':','：');
    if(rest.Length==0||!(char.IsDigit(rest[0])||ZodiacNumberExpansion.IsAnimal(rest[0])||new[]{"特码","平码","正码","平特","特"}.Any(x=>rest.StartsWith(x,StringComparison.Ordinal))))continue;
    market=alias.Market;play=alias.Alias is "门" or "新澳"?"平码":"未注明";body=rest;break;
   }
   foreach(string label in new[]{"特码","平码","正码","平特","特"})if(body.StartsWith(label,StringComparison.Ordinal)){play=label=="特"?"特码":label=="正码"?"平码":label;body=body[label.Length..].TrimStart(' ',',','，',':','：');break;}
   if(!config.Mi&&body.Contains('米')||!config.Tails&&body.Contains('尾')||!config.Slash&&body.Contains('/')||!config.Buy&&body.Contains('买')||!config.Each&&body.Contains('各')&&!body.Contains('尾'))return Recognition.Unknown("当前识别格式或单位已关闭，原文保留。");
   var legacy=atomic?NumberAmountParser.ParseAtomic(part):NumberAmountParser.Parse(part);
   if(market.Length==0&&legacy.IsRecognized)return legacy with{SourceLabel="澳门|"+Play(legacy)};
   var result=ZodiacNumberExpansion.ContainsAnimal(body)?ZodiacNumberExpansion.Parse(body,config.ZodiacTableVersion):atomic?NumberAmountParser.ParseAtomic(body):NumberAmountParser.Parse(body);
   if(!result.IsRecognized)return Recognition.Unknown(result.Evidence) with{SourceLabel=market.Length>0?market+"|"+play:null};
   if(result.Items.All(x=>x.Kind==TargetKind.TailGroup))play="尾组";
   else if(play=="未注明"&&DefaultPlain(result))play="平码";
   result=result with{SourceLabel=(market.Length>0?market:"澳门")+"|"+play};
   return result;
  }
  if(HeaderMessageParser.TryHeader(raw,config,out var header,out var content,out var label))
   return HeaderMessageParser.Parse(content,label,fragment=>Part(header+" "+fragment,true));
  var single=Part(raw);if(parts.Length<2)return single;
  // Classify complete segments before accepting a whole-message parse, so a
  // leading market cannot silently carry over to a later unmarked segment.
  var results=parts.Select(part=>Part(part)).ToList();
  if(results.Any(x=>!x.IsRecognized))return single.IsRecognized?single:Recognition.Unknown("有片段未完整识别，整条保留且不累计任何片段。");
  if(results.Count==1)return results[0];
  if(results.Count==0)return Recognition.Unknown("没有可识别的文字。");
  if(results.Select(x=>x.SourceLabel).Distinct(StringComparer.Ordinal).Count()!=1)return Recognition.Unknown("同条消息的彩种或玩法不同，请分别核对各段；未累计任何片段。");
  // Preserve each original item, including tail kinds and repeated targets. Policy controls admission.
  var items=results.SelectMany(x=>x.Items).ToArray();if(items.Length>NumberAmountParser.MaxItems)return Recognition.Unknown("合计超过500项。");
  return results[0] with{Items=items,Evidence=string.Join("\n",results.Select(x=>x.Evidence)),Warnings=results.SelectMany(x=>x.Warnings).Distinct().ToArray(),ZodiacTableVersion=results.Select(x=>x.ZodiacTableVersion).FirstOrDefault(x=>x!=null)};
 }
}
