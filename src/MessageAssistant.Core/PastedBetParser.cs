using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MessageAssistant.Core;

// Versioned entry point for the reset rules. Legacy recognition remains readable.
public static class PastedBetParser
{
 public const string Version="2026-11-03-manual";
 private const string N=@"[0-9]{1,6}(?:[\p{P}\p{S}\p{Zs}\t]+[0-9]{1,6})*";
 private const string A=@"(?<amount>[0-9]{1,9})(?![0-9.])\s*(?<unit>米|元)?(?=$|[\p{P}\p{S}\s])";
 private static Regex R(string pattern)=>new(pattern,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150));
 private static readonly Regex[] Forms=[
  R(@"\A(?<numbers>"+N+@")[\p{P}\p{S}\p{Zs}\t]*(?:各买|每个|每号|各|个)\s*"+A),
  R(@"\A各\s*(?<amount>[0-9]{1,9})\s*(?<unit>元|米)?\s*[:：]\s*(?<numbers>"+N+@")(?=$|[\p{P}\p{S}\s])"),
  R(@"\A(?<numbers>[0-9]{1,2})\s*(?:/|=|号?买)\s*"+A),
  R(@"\A(?<animals>[鼠牛虎兔龙蛇马羊猴鸡狗猪\p{Zs}、,.]+?)\s*(?:各数\s*"+A+@"|各\s*(?<amount>[0-9]{1,9})\s*(?<unit>米|元)?\s*一个数(?=$|[\p{P}\p{S}\s]))"),
  R(@"\A特(?<animal>[鼠牛虎兔龙蛇马羊猴鸡狗猪])\s*"+A)];
 private static bool Separator(char c)=>char.IsWhiteSpace(c)||char.IsPunctuation(c)||char.IsSymbol(c);
 public static Recognition Parse(string raw,ParserConfiguration config)
 {
  config.Validate();
  if(string.IsNullOrWhiteSpace(raw)||raw.Length>NumberAmountParser.MaxInputLength)return Recognition.Unknown("请输入1—32768字符的下注原文。");
  try
  {
   string text=raw.Normalize(NormalizationForm.FormKC).Replace("\r\n","\n").Replace('\r','\n').Trim();
   string market="新澳门",play="特码";
   foreach(var alias in config.CurrentNewMacauAliases.Select(x=>(x,"新澳门")).Concat(config.HongKongAliases.Select(x=>(x,"香港"))).OrderByDescending(x=>x.x.Length))
    if(text.StartsWith(alias.x,StringComparison.Ordinal)){market=alias.Item2;text=text[alias.x.Length..].TrimStart(' ',':',',','，','：');break;}
   // Explicit plain play overrides the special-play default for this entry only.
   if(text.StartsWith("平码",StringComparison.Ordinal)||text.StartsWith("正码",StringComparison.Ordinal)){play="平码";text=text[2..].TrimStart(' ',':',',','，','：');}
   // Preserve 特生肖 for the total-allocation grammar.
   else if(text.StartsWith("特码",StringComparison.Ordinal)){text=text[2..].TrimStart(' ',':',',','，','：');}
   else if(text.StartsWith('特')&&text.Length>1&&!ZodiacNumberExpansion.IsAnimal(text[1])){text=text[1..].TrimStart();}
   if(Regex.IsMatch(text,@"[三四五]连(?:肖)?",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)))
    return Recognition.Unknown("已发现连肖字样，但组合金额语法尚未确认；原文保留，不混入特码金额。") with{SourceLabel=market+"|连肖待确认",RuleVersion=Version};
   decimal? declared=null;
   var total=R(@"[,，;；\s]*(?:合计|共)\s*(?<amount>[0-9]{1,9})\s*(?:米|元)?\s*\z").Match(text);
   if(total.Success){declared=decimal.Parse(total.Groups["amount"].Value,CultureInfo.InvariantCulture);text=text[..total.Index].Trim();}
   var items=new List<NumberAmount>();var evidence=new List<string>();int segments=0;
   foreach(var line in text.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
   {
    string rest=line;int leading=0;while(leading<rest.Length&&Separator(rest[leading]))leading++;rest=rest[leading..];
    while(rest.Length>0)
    {
     if(++segments>100)return Recognition.Unknown("最多100段，请分批粘贴。");
     var candidates=new List<(int Length,NumberAmount[] Items,string Evidence)>();
     for(int form=0;form<Forms.Length;form++)
     {
      if(form==2&&candidates.Count>0)continue;
      var m=Forms[form].Match(rest);if(!m.Success)continue;
      if(form==4&&play!="特码")return Recognition.Unknown("平码与特生肖写法冲突，请分别核对，不累计。");
      if(form==2&&m.Length<rest.Length&&rest[m.Length..].TrimStart() is var after && after.Length>0 && (after[0] is '/' or '='))continue;
      if(m.Groups["unit"].Value=="米"&&!config.Mi)continue;
      if(form==0&&!config.Each||form==2&&rest.Contains('/')&&!config.Slash||form==2&&rest.Contains('买')&&!config.Buy)continue;
      decimal amount=decimal.Parse(m.Groups["amount"].Value,CultureInfo.InvariantCulture);if(amount<=0)continue;
      NumberAmount[] values;
      if(form>=3)
      {
       string animals=m.Groups[form==4?"animal":"animals"].Value;
       var expanded=ZodiacNumberExpansion.Parse(animals+"各数"+amount.ToString(CultureInfo.InvariantCulture),config.ZodiacTableVersion);
       if(!expanded.IsRecognized)return Recognition.Unknown(expanded.Evidence);
       values=expanded.Items;
       if(form==4){decimal per=amount/values.Length;if(decimal.Round(per,2)!=per)return Recognition.Unknown("生肖总额不能精确平摊到分；余数处理未确认，未累计。");values=values.Select(x=>x with{Amount=per}).ToArray();}
      }
      else
      {
       var nums=Regex.Matches(m.Groups["numbers"].Value,@"[0-9]+",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)).Select(x=>int.Parse(x.Value,CultureInfo.InvariantCulture)).ToArray();
       if(nums.Any(x=>x is <1 or >49))return Recognition.Unknown("存在超出01—49的号码或连写号码，整条未累计。");
       values=nums.Select(n=>new NumberAmount(n.ToString("D2"),amount)).ToArray();
      }
      candidates.Add((m.Length,values,form==4?"特生肖总额平摊，不重复加总额":"每号码金额"));
     }
     if(candidates.Count==0)return Recognition.Unknown("该段未完整明确，整条未累计："+rest[..Math.Min(rest.Length,60)]);
     if(candidates.Select(c=>string.Join(";",c.Items.Select(x=>x.Number+":"+x.Amount))).Distinct().Count()>1)return Recognition.Unknown("存在不同金额解释，请人工核对。");
     var chosen=candidates.OrderByDescending(x=>x.Length).First();items.AddRange(chosen.Items);evidence.Add(chosen.Evidence);
     if(items.Count>NumberAmountParser.MaxItems)return Recognition.Unknown("超过500个号码项，请分批粘贴。");
     rest=rest[chosen.Length..];int skip=0;while(skip<rest.Length&&Separator(rest[skip]))skip++;rest=rest[skip..];
    }
   }
   if(items.Count==0)return Recognition.Unknown("没有完整号码金额明细。");
   decimal sum=items.Sum(x=>x.Amount);
   if(declared.HasValue&&declared!=sum)return Recognition.Unknown($"合计不符：明细{sum:0.##}元，备注{declared:0.##}元；未累计。");
   return new(play+"号码金额",RecognitionMethod.NumberAndAmount,$"{segments}段，{items.Count}个号码项，合计{sum:0.##}元。"+string.Join("；",evidence.Distinct())+(declared.HasValue?"；合计备注一致，未重复加钱。":""),[],items.ToArray(),[],market+"|"+play)
    {RuleVersion=Version,ZodiacTableVersion=text.Any(ZodiacNumberExpansion.IsAnimal)?config.ZodiacTableVersion:null};
  }
  catch(RegexMatchTimeoutException){return Recognition.Unknown("解析超时，请拆分内容后核对。");}
 }
}
