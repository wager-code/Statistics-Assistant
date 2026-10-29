namespace NotificationProbe.Core;

// All mutations occur on the UI thread. Generation invalidates any pending asynchronous snapshot.
public sealed class ProbeSession
{
    public const int Capacity = 1000;
    private long _generation;
    private bool _consented;
    private readonly List<NotificationSample> _samples = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private HashSet<string> _previous = new(StringComparer.Ordinal);
    private readonly List<AuditEntry> _audit = [];
    public IReadOnlyList<NotificationSample> Samples => _samples.AsReadOnly();
    public IReadOnlyList<AuditEntry> Audit => _audit.AsReadOnly();
    public ProbeState State { get; private set; }
    public long Generation => _generation;
    public string? TargetAppId { get; private set; }
    public long SnapshotCount { get; private set; }
    public long RepeatedObservations { get; private set; }
    public long DisappearedFromSnapshot { get; private set; }
    public long TargetReadErrors { get; private set; }
    public long IdentityReadErrors { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public int? ExpectedTestMessages { get; private set; }
    public string? ManualOutcome { get; private set; }
    public int? ObservedTestVersions => _testBaseline is int n ? _samples.Count - n : null;
    private int? _testBaseline;

    public ProbeLease BeginAuthorization(string appId, bool consent)
    {
        if (!consent || string.IsNullOrWhiteSpace(appId)) throw new InvalidOperationException("Explicit consent and target required.");
        ResetData();
        TargetAppId = appId.Trim();
        _consented = true;
        State = ProbeState.AwaitingPermission;
        _generation++;
        Log("Consent", "已确认目标应用和系统快照范围；等待 Windows 授权。");
        return new(_generation, TargetAppId);
    }

    public bool CompleteAuthorization(ProbeLease lease, ListenerAccess access)
    {
        if (!Matches(lease) || State != ProbeState.AwaitingPermission) return false;
        return ApplyAccess(access);
    }

    public ProbeLease? GetReadLease() => State == ProbeState.Running && _consented && TargetAppId is not null
        ? new(_generation, TargetAppId) : null;
    private bool Matches(ProbeLease lease) => lease.Generation == _generation && lease.AppId == TargetAppId && _consented;
    public bool IsCurrent(ProbeLease lease) => State == ProbeState.Running && Matches(lease);

    public void Pause()
    {
        if (State is not (ProbeState.Running or ProbeState.AwaitingPermission)) return;
        _generation++;
        State = ProbeState.Paused;
        _previous.Clear();
        Log("Paused", "读取已暂停；进行中的结果失效。");
    }

    public bool Resume(ListenerAccess access)
    {
        if (!_consented || State != ProbeState.Paused) return false;
        _generation++;
        _previous.Clear(); // A pause is an observation gap, not proof of dropped notifications.
        return ApplyAccess(access);
    }

    public void PermissionLost(ListenerAccess access)
    {
        if (access == ListenerAccess.Allowed) return;
        _generation++;
        State = ProbeState.PermissionDenied;
        _previous.Clear();
        Log("PermissionLost", access.ToString());
    }

    private bool ApplyAccess(ListenerAccess access)
    {
        if (access != ListenerAccess.Allowed)
        {
            State = ProbeState.PermissionDenied;
            Log("AccessResult", access.ToString());
            return false;
        }
        State = ProbeState.Running;
        StartedAt ??= DateTimeOffset.Now;
        Log("AccessResult", "Allowed");
        return true;
    }

    public IReadOnlyList<NotificationSample> Accept(ProbeLease lease, SnapshotResult result)
    {
        if (!IsCurrent(lease)) return [];
        SnapshotCount++;
        TargetReadErrors += result.TargetReadErrors;
        IdentityReadErrors += result.IdentityReadErrors;
        var added = new List<NotificationSample>();
        var current = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sample in result.Samples)
        {
            if (sample.AppId != TargetAppId || sample.Origin != MessageOrigin.WindowsNotification) continue;
            current.Add(sample.Identity);
            if (_seen.Contains(sample.Fingerprint)) { RepeatedObservations++; continue; }
            if (_samples.Count >= Capacity)
            {
                _generation++;
                State = ProbeState.CapacityReached;
                Log("CapacityReached", "达到 1000 个通知版本上限，已停止。请导出后清空并重新授权。");
                break;
            }
            _seen.Add(sample.Fingerprint);
            // Own the array, so callers cannot mutate previously accepted data.
            var owned = sample with { VisibleTexts = sample.VisibleTexts.ToArray() };
            _samples.Add(owned);
            added.Add(owned);
        }
        if (result.TargetReadErrors == 0 && result.IdentityReadErrors == 0 && State == ProbeState.Running)
        {
            DisappearedFromSnapshot += _previous.Except(current).Count();
            _previous = current;
        }
        else _previous.Clear();
        return added;
    }

    public void StartComparison(int expected)
    {
        if (State != ProbeState.Running || expected <= 0 || expected > 10000) throw new InvalidOperationException("需在读取中设置 1–10000 条测试消息。");
        ExpectedTestMessages = expected;
        _testBaseline = _samples.Count;
        ManualOutcome = "Pending";
        Log("ComparisonStarted", $"人工预计发送 {expected} 条；通知版本数量不等于微信消息数量。");
    }

    public void SetManualOutcome(string outcome)
    {
        if (_testBaseline is null || outcome is not ("VisibleTextObserved" or "NoUsableNotification" or "Inconclusive"))
            throw new InvalidOperationException("请先开始人工对照测试。");
        ManualOutcome = outcome;
        Pause(); // No automatic fallback after an unusable-notification decision.
        Log("ManualOutcome", outcome);
    }

    public void Fault(int hresult)
    {
        _generation++;
        State = ProbeState.Faulted;
        Log("ApiError", $"HRESULT 0x{hresult:X8}；已停止读取。");
    }

    public void Revoke()
    {
        _generation++;
        _consented = false;
        State = ProbeState.Revoked;
        TargetAppId = null;
        ResetData();
        Log("LocalRevoked", "已撤销本地授权并清空内存。系统权限需在 Windows 设置中关闭。");
    }

    private void ResetData()
    {
        _samples.Clear(); _seen.Clear(); _previous.Clear(); _audit.Clear();
        SnapshotCount = RepeatedObservations = DisappearedFromSnapshot = TargetReadErrors = IdentityReadErrors = 0;
        StartedAt = null; _testBaseline = null; ExpectedTestMessages = null; ManualOutcome = null;
    }

    private void Log(string code, string detail)
    {
        if (_audit.Count >= 200) _audit.RemoveAt(0);
        _audit.Add(new(DateTimeOffset.Now, code, detail));
    }
}
