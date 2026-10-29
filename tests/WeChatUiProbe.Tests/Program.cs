using WeChatUiProbe;

var tracker = new ObservationTracker();
var tests = 0;
void Check(bool condition) { if (!condition) throw new Exception("Synthetic observation test failed."); tests++; }
Check(tracker.Accept([1, 2], "text", "synthetic"));
Check(!tracker.Accept([1, 2], "text", "synthetic"));
Check(tracker.Accept([1, 3], "text", "synthetic")); // Same content, different UI item must survive.
Check(tracker.Accept([1, 2], "text", "synthetic changed")); // Reused runtime identity is not silently dropped.
Check(tracker.Accept([1, 2], "system", "synthetic"));
var missingRejected = false;
try { tracker.Accept([], "text", "synthetic"); } catch (InvalidOperationException) { missingRejected = true; }
Check(missingRejected);
Check(new ObservationTracker().Accept([1, 2], "text", "synthetic"));
foreach (var invalid in new[] { "", " ", "微信", "WeChat", "Weixin" })
{
    var rejected = false;
    try { UiCapture.FindExactIndependentWindow(invalid, CancellationToken.None); }
    catch (ProbeBoundaryException) { rejected = true; }
    Check(rejected);
}
var canceled = false;
try { UiCapture.FindExactIndependentWindow("SyntheticGroup", new CancellationToken(true)); }
catch (OperationCanceledException) { canceled = true; }
Check(canceled);
Check(GroupHeaderPolicy.Matches("SyntheticGroup", "SyntheticGroup"));
Check(GroupHeaderPolicy.Matches("SyntheticGroup(3)", "SyntheticGroup"));
Check(GroupHeaderPolicy.Matches("SyntheticGroup (3)", "SyntheticGroup"));
Check(GroupHeaderPolicy.Matches("SyntheticGroup（12）", "SyntheticGroup"));
Check(!GroupHeaderPolicy.Matches("SyntheticGroup2(3)", "SyntheticGroup"));
Check(!GroupHeaderPolicy.Matches("Other SyntheticGroup", "SyntheticGroup"));
Check(!GroupHeaderPolicy.Matches("SyntheticGroup(0)", "SyntheticGroup"));
Check(!GroupHeaderPolicy.Matches("SyntheticGroup(3）", "SyntheticGroup"));
Check(!GroupHeaderPolicy.Matches("SyntheticGroup(3) trailing", "SyntheticGroup"));
Check(!GroupHeaderPolicy.Matches("SyntheticGroup\n(3)", "SyntheticGroup"));
Check(GroupHeaderPolicy.Matches("S.[+](3)", "S.[+]"));
Check(!GroupHeaderPolicy.Matches("SyntheticGroup", ""));
Console.WriteLine($"PASS {tests} synthetic observation checks. No real WeChat message read.");
