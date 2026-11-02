using System.Diagnostics;

namespace MessageAssistant.Core;

// A standalone market/play header scopes only this message. Separators inside
// number lists remain possible: accept only a complete, unambiguous parse.
internal static class HeaderMessageParser
{
 private static readonly char[] HeaderSeparators=[',','，',';', '；','\r','\n',':','：'];
 private static bool Separator(char c)=>c is ',' or '，' or ';' or '；' or '\r' or '\n';
 public static bool TryHeader(string raw,ParserConfiguration config,out string header,out string body,out string label)
 {
  header=body=label="";string text=raw.Trim();int split=text.IndexOfAny(HeaderSeparators);
  if(split<1)return false;
  string candidate=text[..split].Trim(),rest=candidate,market="澳门",play="";
  foreach(var alias in config.NewMacauAliases.Select(x=>(Text:x,Market:"新澳门")).Concat(config.MacauAliases.Select(x=>(Text:x,Market:"澳门"))).OrderByDescending(x=>x.Text.Length)){
   if(!rest.StartsWith(alias.Text,StringComparison.Ordinal))continue;
   market=alias.Market;rest=rest[alias.Text.Length..].Trim();play=alias.Text is "门" or "新澳"?"平码":"";break;
  }
  if(rest is "特码" or "特")play="特码";
  else if(rest is "平码" or "正码")play="平码";
  else if(rest.Length!=0)return false;
  if(play.Length==0)return false;
  header=candidate;body=text[(split+1)..];label=market+"|"+play;return true;
 }
 private sealed record Search(int Ways,Recognition[] Parts);
 public static Recognition Parse(string body,string label,Func<string,Recognition> atom)
 {
  int last=body.Length;while(last>0&&(char.IsWhiteSpace(body[last-1])||Separator(body[last-1])))last--;
  body=body[..last];
  if(body.Length==0)return Recognition.Unknown("标题后没有完整的号码金额内容。");
  var cuts=Enumerable.Range(0,body.Length).Where(i=>Separator(body[i])&&(i==0||!Separator(body[i-1]))).Append(body.Length).ToArray();
  if(cuts.Length>513)return Recognition.Unknown("分隔符过多，请拆分或人工核对；未累计任何片段。");
  var timer=Stopwatch.StartNew();int attempts=0;var cache=new Dictionary<int,Search>();
  bool Same(Recognition[] left,Recognition[] right)=>left.SelectMany(x=>x.Items).SequenceEqual(right.SelectMany(x=>x.Items))&&left.Select(x=>x.ZodiacTableVersion).FirstOrDefault(x=>x!=null)==right.Select(x=>x.ZodiacTableVersion).FirstOrDefault(x=>x!=null);
  Search Read(int start)
  {
   while(start<body.Length&&(Separator(body[start])||char.IsWhiteSpace(body[start])))start++;
   if(start==body.Length)return new(1,[]);
   if(cache.TryGetValue(start,out var cached))return cached;
   Search found=new(0,[]);
   foreach(int end in cuts){
    if(end<=start)continue;
    if(++attempts>16384||timer.ElapsedMilliseconds>500)throw new TimeoutException();
    var value=atom(body[start..end]);
    if(!value.IsRecognized||value.Items.Length==0||value.SourceLabel!=label)continue;
    var tail=Read(end);if(tail.Ways==0)continue;
    var path=new[]{value}.Concat(tail.Parts).ToArray();
    if(tail.Ways>1||found.Ways>0&&!Same(found.Parts,path)){found=new(2,[]);break;}
    found=new(1,path);
   }
   return cache[start]=found;
  }
  try{
   var result=Read(0);
   if(result.Ways==0)return Recognition.Unknown("标题下有片段未完整识别、玩法冲突或金额不明确；整条保留且未累计任何片段。");
   if(result.Ways>1)return Recognition.Unknown("逗号可能表示号码分隔或分段金额，存在多种解释；整条保留，未累计任何片段。");
   var items=result.Parts.SelectMany(x=>x.Items).ToArray();
   if(result.Parts.Length>100||items.Length>NumberAmountParser.MaxItems)return Recognition.Unknown("片段超过100段或合计超过500项，请拆分核对。");
   var warnings=result.Parts.SelectMany(x=>x.Warnings).ToList();
   if(items.GroupBy(x=>(x.Kind,int.Parse(x.Number,System.Globalization.CultureInfo.InvariantCulture))).Any(x=>x.Count()>1))warnings.Add("同条消息有重复号码，保留每次追加；人工确认后才累计，不自动合并或丢弃。");
   return new Recognition(result.Parts.Length==1?result.Parts[0].Category:"多段号码与单项金额",RecognitionMethod.NumberAndAmount,"使用本条独立标题“"+label.Replace('|',' ')+"”；"+result.Parts.Length+"个完整片段，不继承其他消息。\n"+string.Join("\n",result.Parts.Select(x=>x.Evidence)),[],items,warnings.Distinct().ToArray(),label,result.Parts.Select(x=>x.SourceUnit).Distinct().Count()==1?result.Parts[0].SourceUnit:null){ZodiacTableVersion=result.Parts.Select(x=>x.ZodiacTableVersion).FirstOrDefault(x=>x!=null)};
  }catch(TimeoutException){return Recognition.Unknown("分段匹配达到复杂度或时间限制，请拆分核对；未累计任何片段。");}
 }
}
