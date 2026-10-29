using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NotificationProbe.Core;

public enum ProbeState { Idle, AwaitingPermission, Running, Paused, Revoked, PermissionDenied, Faulted, CapacityReached }
public enum ListenerAccess { Unspecified, Allowed, Denied }
public enum MessageOrigin { WindowsNotification, ImportedText, Synthetic }

// Group and sender are intentionally unknown: the visible title is not reliable evidence of either.
public sealed record NotificationSample(string AppId, string AppName, uint NotificationId,
    DateTimeOffset CreatedAt, DateTimeOffset ObservedAt, string[] VisibleTexts,
    MessageOrigin Origin = MessageOrigin.WindowsNotification, string? GroupName = null, string? Sender = null,
    bool TextWasTruncated = false)
{
    public string Title => VisibleTexts.FirstOrDefault() ?? "（无可见文本）";
    public string Body => string.Join(Environment.NewLine, VisibleTexts.Skip(1));
    public string CreatedDisplay => CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz");
    public string SourceDisplay => $"{AppName} | {AppId} | ID {NotificationId} | {Origin}";
    public string Interpretation => "群名/发送者：无法确认；上方为原始可见文本" + (TextWasTruncated ? "；文本已截断" : "");
    public string Identity => JsonSerializer.Serialize(new { AppId, NotificationId, CreatedAt = CreatedAt.UtcTicks });
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new { Identity, VisibleTexts, Origin }))));
}

public sealed record ProbeLease(long Generation, string AppId);
public sealed record AuditEntry(DateTimeOffset Time, string Code, string Detail);
public sealed record SnapshotResult(IReadOnlyList<NotificationSample> Samples, int TargetReadErrors, int IdentityReadErrors = 0);

// A lazy envelope permits checking only app identity before touching notification payloads.
public interface INotificationEnvelope
{
    string AppId { get; }
    NotificationSample ReadTarget();
}

public static class TargetFilter
{
    public static SnapshotResult Read(IEnumerable<INotificationEnvelope> envelopes, string target, Func<bool> isAuthorized)
    {
        if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException("Exact target identity required.", nameof(target));
        var samples = new List<NotificationSample>();
        int errors = 0, identityErrors = 0;
        foreach (var envelope in envelopes)
        {
            if (!isAuthorized()) return new SnapshotResult([], 0);
            string appId;
            try { appId = envelope.AppId; }
            catch { identityErrors++; continue; }
            if (!string.Equals(appId, target, StringComparison.Ordinal)) continue;
            try
            {
                var sample = envelope.ReadTarget();
                if (sample.AppId == target && sample.Origin == MessageOrigin.WindowsNotification) samples.Add(sample);
            }
            catch { errors++; } // No exception text or foreign payload enters logs.
        }
        return isAuthorized() ? new SnapshotResult(samples, errors, identityErrors) : new SnapshotResult([], 0);
    }
}
