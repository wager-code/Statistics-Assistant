namespace MessageAssistant.Core;

public sealed class RuleEngine
{
    public Recognition Recognize(string raw, string group, MessageOrigin origin,
        IEnumerable<KeywordRule> rules, IEnumerable<HumanMemory> memories,string? memoryScope=null,ParserConfiguration? configuration=null)
    {
        if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("请输入消息原文。");
        if (raw.Length > NumberAmountParser.MaxInputLength) throw new ArgumentException("每条消息最多 32768 字符。");
        var fingerprint = TextIdentity.Fingerprint(memoryScope??group, raw, origin);
        var memory = memories.FirstOrDefault(m => m.Fingerprint == fingerprint);
        if (memory is not null)
        {
            if (!NumberAmountParser.HasValidTargets(memory.Decision)) return Recognition.Unknown("保存的人工经验含超范围号码或无效金额，请重新人工核对。");
            return memory.Decision with { Method = RecognitionMethod.HumanMemory,
                Evidence = "使用同一群组、相同规范化原文和相同来源类型的人工经验；仍需抽查。原依据：" + memory.Decision.Evidence };
        }
        var numeric = configuration is null?NumberAmountParser.Parse(raw):MessageClassification.Parse(raw,configuration);
        if (numeric.IsRecognized) return numeric;
        // Numeric-looking but unsupported messages must not be promoted by a broad keyword rule.
        if (raw.Any(char.IsDigit) && (raw.Contains('各') || raw.Contains('/') || raw.Contains('买') || raw.Contains('尾') || raw.All(c => char.IsDigit(c) || char.IsWhiteSpace(c) || ".,，、;；-".Contains(c)))) return numeric;
        var text = TextIdentity.Normalize(raw);
        var matches = rules.Where(r => r.Enabled && AlertPolicy.ScopeMatches(r,group,memoryScope))
            .Select(r => new { Rule = r, Terms = r.Keywords.Where(k => !string.IsNullOrWhiteSpace(k) && text.Contains(TextIdentity.Normalize(k), StringComparison.OrdinalIgnoreCase)).ToArray() })
            .Where(m => m.Terms.Length > 0).ToArray();
        if (matches.Length == 0) return Recognition.Unknown("没有匹配的规则或人工经验；消息已完整保留，可人工归类。");
        var categories = matches.Select(m => m.Rule.Category).Distinct(StringComparer.Ordinal).ToArray();
        if (categories.Length != 1) return Recognition.Unknown("规则命中多个不同类别：" + string.Join("、", categories) + "。请人工判断。");
        return new(categories[0], RecognitionMethod.KeywordRule,
            "命中规则：" + string.Join("；", matches.Select(m => m.Rule.Name + "（" + string.Join("、", m.Terms) + "）")),
            matches.SelectMany(m => m.Terms).Distinct().ToArray(), [], []);
    }
}
