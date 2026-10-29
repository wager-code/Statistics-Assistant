using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MessageAssistant.Core;

public static class NumberAmountParser
{
    public const int MaxInputLength = 32768;
    public const int MaxItems = 500;
    public const decimal MaxAmount = 999999999.99m;
    private const string Amount = @"(?<amount>[0-9]{1,9}(?:\.[0-9]{1,2})?|[零〇一二两三四五六七八九十百千]+)\s*(?<unit>元|米)?";
    private const string List = @"(?<numbers>[0-9]{1,4}(?:[\s.,，、;；\-]+[0-9]{1,4})*[\s.,，、;；]*)";
    private const string End = @"[\s,，;；]*\z";
    private static Regex Pattern(string body) => new(@"\A\s*" + body + End, RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, TimeSpan.FromMilliseconds(150));
    private static readonly Regex Each = Pattern(List + @"各\s*" + Amount);
    private static readonly Regex Slash = Pattern(@"(?<numbers>[0-9]{1,4})\s*/\s*" + Amount);
    private static readonly Regex Buy = Pattern(@"(?<numbers>[0-9]{1,4})\s*号?\s*买\s*" + Amount);
    private static readonly Regex Tail = Pattern(@"(?<numbers>[0-9](?:[\s.,，、;；\-]+[0-9])*)\s*尾\s*各\s*" + Amount);
    private static readonly Regex Trailing = Pattern(@"(?<numbers>[0-9]{1,4}(?:\s*[,，]\s*[0-9]{1,4})+)\s*[,，][ \t]+(?<amount>[1-9][0-9]{0,8}(?:\.[0-9]{1,2})?)\s*(?<unit>元|米)?");
    private static readonly Regex Number = new(@"[0-9]{1,4}", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public static Recognition Parse(string raw)
    {
        try { return ParseCore(raw); }
        catch (RegexMatchTimeoutException) { return Recognition.Unknown("格式匹配超时，原文保留到未归类，请拆分或人工复核。"); }
        catch (ArgumentException) { return Recognition.Unknown("文本包含无法规范化的字符，原文保留到未归类。"); }
    }
    private static Recognition ParseCore(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Recognition.Unknown("请输入一条消息。");
        if (raw.Length > MaxInputLength) return Recognition.Unknown("文本超过 32768 字符，请拆分后测试。");
        var normalized = raw.Normalize(NormalizationForm.FormKC);
        var (context, body, label) = BetContext.ReadPrefix(normalized);
        var kind = TargetKind.Number;
        string format = "编号清单＋各＋金额";
        var match = Tail.Match(body);
        if (match.Success) { kind = TargetKind.TailGroup; format = "尾数组清单＋各＋金额"; }
        else
        {
            match = Each.Match(body);
            if (!match.Success) { match = Slash.Match(body); format = "号码 / 单项金额"; }
            if (!match.Success) { match = Buy.Match(body); format = "号码号买金额"; }
            if (!match.Success) { match = Trailing.Match(body); format = "逗号末项金额（已确认的约定）"; }
        }
        if (!match.Success) return Recognition.Unknown("未完整匹配已支持的格式；原文保留到未归类，等待人工判断。");
        string amountText = match.Groups["amount"].Value;
        if (!TryAmount(amountText, out decimal amount) || amount <= 0)
            return Recognition.Unknown("金额无法明确解释，或不是大于 0 的有效金额；请人工核对。");
        var numbers = Number.Matches(match.Groups["numbers"].Value).Select(m => m.Value).ToArray();
        if (numbers.Length > MaxItems) return Recognition.Unknown("单条编号超过 500 项，请拆分测试。");
        if (kind == TargetKind.Number && numbers.Any(n => !int.TryParse(n, out var value) || value is < 1 or > 49))
            return Recognition.Unknown("存在超出 1–49 的具体号码；不截取有效部分，整条保留到未归类。");
        var warnings = new List<string>();
        if (numbers.GroupBy(n => int.Parse(n, CultureInfo.InvariantCulture)).Any(g => g.Count() > 1))
            warnings.Add("存在重复号码或尾组，已全部保留，未合并或累计，请人工核对。");
        if (format.StartsWith("逗号")) warnings.Add("按你确认的约定：最后逗号后独立数值是单项金额，不是号码。请重点复核。");
        if (kind == TargetKind.TailGroup) warnings.Add("金额属于每个尾数组；未展开为具体号码，连字符仅作清单分隔。");
        string unit = match.Groups["unit"].Value;
        string evidence = $"完整匹配：{format}；{numbers.Length} 个{(kind == TargetKind.TailGroup ? "尾组" : "号码")}；原文金额 {amountText}，解析为 {amount.ToString("0.##", CultureInfo.InvariantCulture)} 元。";
        if (unit == "米") evidence += " 按已确认规则将“米”解释为元。";
        if (label is not null) evidence += $" 保留原文标签“{label}”，未改写标签含义。";
        evidence += $" 统计类别：{context.Display}；未写类别默认澳门，普通号码未写特默认平码；平特单独保留。";
        return new(kind == TargetKind.TailGroup ? "尾数组与单项金额" : "号码与单项金额", RecognitionMethod.NumberAndAmount,
            evidence, [], numbers.Select(n => new NumberAmount(n, amount, kind)).ToArray(), warnings.ToArray(), label, unit, context.Market, context.Play);
    }

    public static Recognition ParseCorrection(string numbers, string amount, TargetKind kind = TargetKind.Number, string? label = null,
        BetMarket? market = null, BetPlay? play = null)
    {
        if (kind == TargetKind.TailGroup) numbers = numbers.Replace("尾组", "").Replace("尾", "");
        var result = Parse(numbers.Trim() + (kind == TargetKind.TailGroup ? "尾各" : "各") + amount.Trim());
        if (!result.IsRecognized) throw new ArgumentException(result.Evidence);
        return result with { Method = RecognitionMethod.Manual, Evidence = "人工填写并确认的清单、单项金额与开奖类别/玩法。", SourceLabel = label,
            Market = market ?? result.Market, Play = play ?? result.Play };
    }

    public static bool HasValidTargets(Recognition result) => (result.Market is null || Enum.IsDefined(result.Market.Value))
        && (result.Play is null || Enum.IsDefined(result.Play.Value)) && result.Items.All(item => item.Amount > 0 && item.Amount <= MaxAmount && decimal.Round(item.Amount, 2) == item.Amount &&
        int.TryParse(item.Number, out int n) && (item.Kind == TargetKind.Number ? n is >= 1 and <= 49 : item.Kind == TargetKind.TailGroup && n is >= 0 and <= 9));

    private static bool TryAmount(string text, out decimal amount)
    {
        if (decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)) return true;
        const string digits = "零一二三四五六七八九";
        if (text.Length == 1 && (digits.Contains(text[0]) || text[0] is '两' or '〇'))
        { amount = text[0] == '两' ? 2 : text[0] == '〇' ? 0 : digits.IndexOf(text[0]); return true; }
        int total = 0, pending = -1, previousUnit = 10000;
        bool zero = false, sawUnit = false;
        foreach (char c in text)
        {
            int digit = c == '两' ? 2 : c == '〇' ? 0 : digits.IndexOf(c);
            if (digit >= 0)
            {
                if (digit == 0) { if (!sawUnit || pending >= 0 || zero || previousUnit <= 10) return false; zero = true; continue; }
                if (pending >= 0) return false;
                pending = digit; continue;
            }
            int unit = c switch { '十' => 10, '百' => 100, '千' => 1000, _ => 0 };
            if (unit == 0 || unit >= previousUnit) return false;
            if (pending < 0 && !(unit == 10 && !sawUnit && total == 0)) return false;
            total += (pending < 0 ? 1 : pending) * unit;
            pending = -1; previousUnit = unit; sawUnit = true; zero = false;
        }
        if (pending >= 0 && previousUnit >= 100 && !zero) return false;
        if (zero && pending < 0) return false;
        amount = total + Math.Max(pending, 0); return sawUnit;
    }
}
