using System.Text.RegularExpressions;

namespace MessageAssistant.Core;

// Only explicit per-number expressions are expanded. No zodiac/group amount,
// combination splitting, lottery settlement or calendar-boundary inference.
public static class ZodiacNumberExpansion
{
    private const string Animals="马蛇龙兔虎牛鼠猪狗鸡猴羊";
    private static readonly Regex Pattern=new(@"\A\s*(?<animals>[鼠牛虎兔龙蛇马羊猴鸡狗猪\s.、,，-]+?)\s*(?:各数\s*(?<amount>.+)|各\s*(?<amount>.+?)\s*一个数)\s*[,，]*\z",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    public static bool IsAnimal(char value)=>Animals.Contains(value);
    public static bool ContainsAnimal(string value)=>value.Any(IsAnimal);
    public static Recognition Parse(string text,string? tableVersion)
    {
        try{
            var match=Pattern.Match(text);
            if(!match.Success)return Recognition.Unknown("生肖金额作用对象尚不明确：仅支持各数X或各X一个数；整生肖、连肖和复式请人工核对。");
            if(tableVersion!="2026-horse")return Recognition.Unknown("请先在解析设置选择适用的生肖号码表；不按今天的年份推定历史消息。");
            var amount=NumberAmountParser.Parse("01各"+match.Groups["amount"].Value.Trim());
            if(!amount.IsRecognized)return Recognition.Unknown(amount.Evidence);
            char[] animals=match.Groups["animals"].Value.Where(IsAnimal).ToArray();
            if(animals.Length is 0 or >12||animals.Distinct().Count()!=animals.Length)return Recognition.Unknown("生肖清单为空、过长或有重复，请人工核对，不自动增加金额。");
            var items=animals.SelectMany(animal=>Enumerable.Range(1,49).Where(n=>Animals[(n-1)%12]==animal).Select(n=>new NumberAmount(n.ToString("D2"),amount.Items[0].Amount))).ToArray();
            return new Recognition("生肖按号码金额",RecognitionMethod.NumberAndAmount,"按手动选择的2026马年表，将"+string.Join("、",animals)+"展开为"+items.Length+"个号码，每号码独立金额；原文保留。",[],items,["号码表由用户选择，不自动按日期或期号切换。"],SourceUnit:amount.SourceUnit){ZodiacTableVersion=tableVersion};
        }catch(RegexMatchTimeoutException){return Recognition.Unknown("生肖表达式匹配超时，原文保留，请人工核对。");}
    }
}
