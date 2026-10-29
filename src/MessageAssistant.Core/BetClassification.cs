using System.Text;
using System.Text.RegularExpressions;

namespace MessageAssistant.Core;

public enum BetMarket { Macau, NewMacau, HongKong }
public enum BetPlay { Flat, Special, FlatSpecial }

public sealed record BetContext(BetMarket Market, BetPlay Play)
{
    public string MarketLabel => MarketName(Market);
    public string PlayLabel => PlayName(Play);
    public string Display => MarketLabel + " · " + PlayLabel;
    public static string MarketName(BetMarket value) => value switch
    { BetMarket.Macau => "澳门", BetMarket.NewMacau => "新澳门", BetMarket.HongKong => "香港", _ => "无效类别" };
    public static string PlayName(BetPlay value) => value switch
    { BetPlay.Flat => "平码", BetPlay.Special => "特码", BetPlay.FlatSpecial => "平特", _ => "无效玩法" };

    // Long tokens precede short tokens. 平特 is its own play, never a substring match for 特.
    private static readonly Regex Prefix = new(@"\A\s*(?<label>(?<market>新澳门|新澳門|新澳|老澳门|老澳門|老澳|澳门|澳門|香港|澳|港)?[\s,，:：]*(?<play>门特|門特|平特|特码|特碼|平码|平碼|正码|正碼|特|门|門)?)[\s,，:：]*",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, TimeSpan.FromMilliseconds(100));

    public static (BetContext Context, string Body, string? Label) ReadPrefix(string text)
    {
        text = text.Normalize(NormalizationForm.FormKC);
        var match = Prefix.Match(text);
        string market = match.Groups["market"].Value;
        string play = match.Groups["play"].Value;
        var context = new BetContext(market.StartsWith("新", StringComparison.Ordinal) ? BetMarket.NewMacau
            : market is "香港" or "港" ? BetMarket.HongKong : BetMarket.Macau,
            play == "平特" ? BetPlay.FlatSpecial : play is "门特" or "門特" or "特码" or "特碼" or "特" ? BetPlay.Special : BetPlay.Flat);
        bool explicitLabel = market.Length > 0 || play.Length > 0;
        return (context, explicitLabel ? text[match.Length..] : text,
            explicitLabel ? match.Groups["label"].Value.Trim().Trim(',', '，', ':', '：') : null);
    }

    public static BetContext For(MessageRecord message)
    {
        // Legacy payloads lack these fields. Derive their context without rewriting raw/audited data.
        var inferred = ReadPrefix(message.RecognitionText).Context;
        return new(message.Current.Market ?? inferred.Market, message.Current.Play ?? inferred.Play);
    }
}
