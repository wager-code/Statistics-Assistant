using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MessageAssistant.Core;

public enum MessageOrigin { ManualInput, Synthetic, ImportedText, WindowsNotification, WeChatGroup }
public enum ReviewStatus { Unreviewed, Confirmed, Corrected, Returned }
public enum RecognitionMethod { None, NumberAndAmount, KeywordRule, HumanMemory, Manual }
public enum TargetKind { Number, TailGroup }
public sealed record NumberAmount(string Number, decimal Amount, TargetKind Kind = TargetKind.Number)
{
    public string TargetDisplay => Kind == TargetKind.TailGroup ? Number + "尾组" : Number;
    public string AmountDisplay => $"{Amount:0.##} 元 / {(Kind == TargetKind.TailGroup ? "尾组" : "项")}";
    public string Display => $"{TargetDisplay}  →  {AmountDisplay}";
}
public sealed record Recognition(string? Category, RecognitionMethod Method, string Evidence,
    string[] Keywords, NumberAmount[] Items, string[] Warnings, string? SourceLabel = null, string? SourceUnit = null)
{
    public bool IsRecognized => !string.IsNullOrWhiteSpace(Category);
    public static Recognition Unknown(string reason) => new(null, RecognitionMethod.None, reason, [], [], []);
    public string Summary => IsRecognized ? Category! : "未归类";
}
public sealed record KeywordRule(string Id, string Name, string Category, string[] Keywords,
    string? GroupScope = null, bool Enabled = true)
{
    public string Display => $"{(Enabled ? "启用" : "暂停")} · {Name} → {Category} · {string.Join("、", Keywords)} · {GroupScope ?? "全部群组"}";
}
public sealed record HumanMemory(string Fingerprint, Recognition Decision, string SourceMessageId);
public sealed record MessageRecord(string Id, string Fingerprint, string GroupName, string RawText,
    MessageOrigin Origin, DateTimeOffset CreatedAt, Recognition Automatic, Recognition Current,
    ReviewStatus ReviewStatus = ReviewStatus.Unreviewed, string? ReviewNote = null, DateTimeOffset? ReviewedAt = null, int Revision = 0)
{
    public NativeMessageIdentity? NativeIdentity {get;init;}
    public bool? ImportHadTimestamp {get;init;}
    public bool ExcludedFromReports { get; init; }
    public string? DispositionNote { get; init; }
    public DateTimeOffset? DispositionAt { get; init; }
    public bool IsHumanReviewed => Current.IsRecognized && (ReviewStatus is ReviewStatus.Confirmed or ReviewStatus.Corrected);
    public RecordAuditState AuditState => ExcludedFromReports ? RecordAuditState.Excluded : IsHumanReviewed ? RecordAuditState.Reviewed : RecordAuditState.Pending;
    public string AuditLabel => RecordAudit.StateName(AuditState);
    public SourceEvidence SourceEvidence => RecordAudit.Source(this);
    public string RecognitionText=>NativeIdentity is null?RawText:SourceTextView.ForWeChat(RawText).Text;
    public string ExperienceFingerprint=>TextIdentity.Fingerprint(NativeIdentity?.RoomId??GroupName,RecognitionText,Origin);
    public bool IsRecognized => Current.IsRecognized;
    public string Heading => $"{(ExcludedFromReports ? "已排除报告 · " : "")}{(Current.SourceLabel is null ? "" : Current.SourceLabel + " · ")}{Current.Summary} · {ReviewLabel}";
    public string Preview => RawText.Length > 110 ? RawText[..110] + "…" : RawText;
    public string Metadata => $"{GroupName} · {CreatedAt.ToLocalTime():MM-dd HH:mm:ss} · {OriginLabel}"+(NativeIdentity is null?"":" · ID "+NativeIdentity.ServerId);
    public string OriginLabel => Origin switch { MessageOrigin.ManualInput => "手动输入", MessageOrigin.Synthetic => "演示数据", MessageOrigin.ImportedText => "手动导入", MessageOrigin.WeChatGroup=>"微信监控", _ => "Windows 通知" };
    public string ReviewLabel => ReviewStatus switch { ReviewStatus.Confirmed => "人工确认", ReviewStatus.Corrected => "人工纠正", ReviewStatus.Returned => "人工退回未归类", _ => "待人工复核" };
}
public sealed record ReviewEvent(string Id, string MessageId, DateTimeOffset At, string Action,
    Recognition Before, Recognition After, string? Note, bool Remembered = false)
{
    public int? BeforeRevision { get; init; }
    public int? AfterRevision { get; init; }
    public ReviewStatus? BeforeReview { get; init; }
    public ReviewStatus? AfterReview { get; init; }
    public bool? BeforeExcluded { get; init; }
    public bool? AfterExcluded { get; init; }
}
public sealed record MessageStats(long Total, long Recognized, long Unclassified, long PendingReview);
public sealed record SubmitResult(MessageRecord Message, bool Duplicate);
public sealed record BatchPreview(int Line, string RawText, Recognition Result)
{
    public string Heading => $"第 {Line} 行 · {(Result.SourceLabel is null ? "" : Result.SourceLabel + " · ")}{Result.Summary}";
    public string Fields => Result.Items.Length == 0 ? Result.Evidence : string.Join("；", Result.Items.Select(i => i.Display));
    public string Notes => string.Join("\n", Result.Warnings);
}

public static class TextIdentity
{
    public static string Normalize(string text) => Regex.Replace(text.Normalize(NormalizationForm.FormKC).Replace("\r\n", "\n"), @"\s+", " ", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)).Trim();
    public static string Fingerprint(string group, string text, MessageOrigin origin) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { Group = Normalize(group), Text = Normalize(text), Origin = origin }))));
}
public static class AssistantJson
{
    public static JsonSerializerOptions Options { get; } = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
}
