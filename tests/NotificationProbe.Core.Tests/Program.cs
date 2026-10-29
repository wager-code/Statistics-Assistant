using NotificationProbe.Core;

// Dependency-free executable tests: all notification payloads are explicitly SYNTHETIC.
// Exit code != 0 fails scripts/Test.ps1 and CI. This does not test Windows permissions or WeChat.
int passed = 0, failed = 0;
void Check(bool condition, string message = "Assertion failed") { if (!condition) throw new Exception(message); }
void Test(string name, Action test)
{
    try { test(); Console.WriteLine($"PASS {name}"); passed++; }
    catch (Exception ex) { Console.WriteLine($"FAIL {name}: {ex.Message}"); failed++; }
}
NotificationSample Sample(uint id = 1, string body = "SYNTHETIC: numbered test", string app = "test.target", MessageOrigin origin = MessageOrigin.WindowsNotification)
    => new(app, "SYNTHETIC FIXTURE", id, DateTimeOffset.Parse("2026-10-27T10:00:00+08:00"), DateTimeOffset.Now,
        ["SYNTHETIC TITLE", body], origin);
(ProbeSession s, ProbeLease lease) Running()
{
    var s = new ProbeSession();
    var lease = s.BeginAuthorization("test.target", true);
    Check(s.CompleteAuthorization(lease, ListenerAccess.Allowed));
    return (s, lease);
}
void Throws(Action action)
{
    bool threw = false; try { action(); } catch (InvalidOperationException) { threw = true; }
    Check(threw);
}
Test("No read lease before consent", () => Check(new ProbeSession().GetReadLease() is null));
Test("Consent and exact target required", () =>
{
    Throws(() => new ProbeSession().BeginAuthorization("test.target", false));
    Throws(() => new ProbeSession().BeginAuthorization(" ", true));
});
Test("Denied and dismissed permissions fail closed", () =>
{
    foreach (var access in new[] { ListenerAccess.Denied, ListenerAccess.Unspecified })
    {
        var s = new ProbeSession(); var lease = s.BeginAuthorization("test.target", true);
        Check(!s.CompleteAuthorization(lease, access)); Check(s.GetReadLease() is null);
        Check(s.Audit.Any(a => a.Detail == access.ToString()));
    }
});
Test("Non-target payload getter is never invoked", () =>
{
    var foreign = new Envelope("other", () => throw new Exception("PRIVATE MUST NOT BE READ"));
    var target = new Envelope("test.target", () => Sample());
    var result = TargetFilter.Read([foreign, target], "test.target", () => true);
    Check(foreign.Reads == 0 && target.Reads == 1 && result.Samples.Count == 1);
});
Test("Target matching is exact, not substring or display name", () =>
{
    var other = new Envelope("test.target.other", () => Sample(app: "test.target.other"));
    Check(TargetFilter.Read([other], "test.target", () => true).Samples.Count == 0 && other.Reads == 0);
});
Test("Authorization loss during lazy projection discards results", () =>
{
    bool authorized = true;
    var target = new Envelope("test.target", () => { authorized = false; return Sample(); });
    Check(TargetFilter.Read([target], "test.target", () => authorized).Samples.Count == 0);
});
Test("Target item exception isolated", () =>
{
    var bad = new Envelope("test.target", () => throw new Exception("SYNTHETIC error"));
    var good = new Envelope("test.target", () => Sample());
    var result = TargetFilter.Read([bad, good], "test.target", () => true);
    Check(result.TargetReadErrors == 1 && result.Samples.Count == 1);
});
Test("Repeated snapshots deduplicate content, preserving update versions", () =>
{
    var (s, lease) = Running();
    s.Accept(lease, new([Sample()], 0)); s.Accept(lease, new([Sample()], 0));
    s.Accept(lease, new([Sample(body: "SYNTHETIC updated")], 0));
    Check(s.Samples.Count == 2 && s.RepeatedObservations == 1 && s.SnapshotCount == 3);
});
Test("Same text in distinct ids and creation times stays distinct", () =>
{
    var (s, lease) = Running();
    var reused = Sample() with { CreatedAt = Sample().CreatedAt.AddMinutes(1) };
    s.Accept(lease, new([Sample(), Sample(2), reused], 0));
    Check(s.Samples.Count == 3);
});
Test("Fingerprint unambiguously separates text fields", () =>
{
    var a = Sample() with { VisibleTexts = ["a\nb", "c"] };
    var b = Sample() with { VisibleTexts = ["a", "b\nc"] };
    Check(a.Fingerprint != b.Fingerprint);
});
Test("Pause invalidates in-flight results", () =>
{
    var (s, lease) = Running(); s.Pause(); s.Accept(lease, new([Sample()], 0));
    Check(s.Samples.Count == 0 && s.GetReadLease() is null);
    Check(s.Resume(ListenerAccess.Allowed)); Check(!s.IsCurrent(lease));
});
Test("Pause during permission prompt rejects stale grant", () =>
{
    var s = new ProbeSession(); var lease = s.BeginAuthorization("test.target", true); s.Pause();
    Check(!s.CompleteAuthorization(lease, ListenerAccess.Allowed));
    Check(!s.Resume(ListenerAccess.Denied) && s.GetReadLease() is null);
});
Test("Revoke clears private data and rejects late grant/results/resume", () =>
{
    var (s, lease) = Running(); s.Accept(lease, new([Sample()], 0)); s.Revoke();
    s.Accept(lease, new([Sample(2)], 0));
    Check(s.Samples.Count == 0 && s.TargetAppId is null && !s.Resume(ListenerAccess.Allowed));
    Check(!s.CompleteAuthorization(lease, ListenerAccess.Allowed));
});
Test("Target switch clears old session and invalidates lease", () =>
{
    var (s, lease) = Running(); s.Accept(lease, new([Sample()], 0));
    s.BeginAuthorization("new.target", true); s.Accept(lease, new([Sample()], 0));
    Check(s.Samples.Count == 0 && !s.IsCurrent(lease));
});
Test("OS permission loss stops reading and is audited", () =>
{
    var (s, lease) = Running(); s.PermissionLost(ListenerAccess.Denied);
    s.Accept(lease, new([Sample()], 0));
    Check(s.Samples.Count == 0 && s.State == ProbeState.PermissionDenied);
    Check(s.Audit.Any(a => a.Code == "PermissionLost"));
});
Test("Foreign and simulated messages cannot enter real session", () =>
{
    var (s, lease) = Running();
    s.Accept(lease, new([Sample(app: "foreign"), Sample(origin: MessageOrigin.Synthetic)], 0));
    Check(s.Samples.Count == 0);
});
Test("Disappearance is tracked separately, including partial errors", () =>
{
    var (s, lease) = Running(); s.Accept(lease, new([Sample()], 0)); s.Accept(lease, new([], 1));
    Check(s.DisappearedFromSnapshot == 0 && s.TargetReadErrors == 1);
    s.Accept(lease, new([Sample()], 0)); s.Accept(lease, new([], 0));
    Check(s.DisappearedFromSnapshot == 1);
});
Test("Pause gap never invents a disappearance", () =>
{
    var (s, lease) = Running(); s.Accept(lease, new([Sample()], 0)); s.Pause(); s.Resume(ListenerAccess.Allowed);
    s.Accept(s.GetReadLease()!, new([], 0)); Check(s.DisappearedFromSnapshot == 0);
});
Test("Manual comparison excludes old snapshots and stops on no usable notification", () =>
{
    var (s, lease) = Running(); s.Accept(lease, new([Sample()], 0)); s.StartComparison(3);
    s.Accept(lease, new([Sample(), Sample(2)], 0));
    Check(s.ObservedTestVersions == 1 && s.ExpectedTestMessages == 3);
    s.SetManualOutcome("NoUsableNotification");
    Check(s.State == ProbeState.Paused && s.ManualOutcome == "NoUsableNotification");
});
Test("Invalid comparison inputs rejected", () =>
{
    Throws(() => new ProbeSession().StartComparison(3));
    var (s, _) = Running(); Throws(() => s.StartComparison(0)); Throws(() => s.StartComparison(10001));
    Throws(() => s.SetManualOutcome("VisibleTextObserved"));
});
Test("Capacity fail closes without unbounded retained history", () =>
{
    var (s, lease) = Running();
    s.Accept(lease, new(Enumerable.Range(1, ProbeSession.Capacity + 1).Select(i => Sample((uint)i)).ToArray(), 0));
    Check(s.Samples.Count == ProbeSession.Capacity && s.State == ProbeState.CapacityReached && s.GetReadLease() is null);
});
Test("Failure audit excludes raw payloads", () =>
{
    var (s, lease) = Running(); s.Accept(lease, new([Sample()], 0)); s.Fault(unchecked((int)0x80070005));
    Check(s.State == ProbeState.Faulted && s.GetReadLease() is null);
    Check(s.Audit.Last().Detail.Contains("80070005") && s.Audit.All(a => !a.Detail.Contains("SYNTHETIC TITLE")));
});
Test("Unknown source identity failures are distinct from target text failures", () =>
{
    var result = TargetFilter.Read([new UnknownIdentityEnvelope()], "test.target", () => true);
    Check(result.IdentityReadErrors == 1 && result.TargetReadErrors == 0 && result.Samples.Count == 0);
    var (s, lease) = Running(); s.Accept(lease, new([Sample()], 0)); s.Accept(lease, result);
    Check(s.DisappearedFromSnapshot == 0 && s.IdentityReadErrors == 1);
});
Test("Visible text budget bounds total payload and marks truncation", () =>
{
    var result = VisibleTextLimit.Apply([new string('a', 20000), new string('b', 20000)]);
    Check(result.Truncated && result.Texts.Sum(t => t.Length) == VisibleTextLimit.MaxCharacters);
    Check(VisibleTextLimit.Apply(Enumerable.Repeat("a", 40)).Texts.Length == VisibleTextLimit.MaxElements);
});
Test("Visible text limit preserves empty payload and surrogate pairs", () =>
{
    Check(!VisibleTextLimit.Apply([]).Truncated);
    var result = VisibleTextLimit.Apply([new string('a', 32767) + "\U0001F600"]);
    Check(result.Truncated && result.Texts[0].Length == 32767);
});
Console.WriteLine($"Synthetic core tests: {passed} passed, {failed} failed. Windows/WeChat integration NOT tested.");
return failed == 0 ? 0 : 1;

sealed class Envelope(string appId, Func<NotificationSample> read) : INotificationEnvelope
{
    public int Reads { get; private set; }
    public string AppId => appId;
    public NotificationSample ReadTarget() { Reads++; return read(); }
}

sealed class UnknownIdentityEnvelope : INotificationEnvelope
{
    public string AppId => throw new Exception("SYNTHETIC unavailable identity");
    public NotificationSample ReadTarget() => throw new Exception("Must not read unknown-source payload.");
}
