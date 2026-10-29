namespace MessageAssistant.Receiving;

public enum ReceiveScenario { Normal, Muted, OtherChat }
public sealed record ScenarioResult(ReceiveScenario Scenario,int Expected,int Received,int Missing,int DuplicateTokens,bool Synthetic);
public sealed class ReceiveAcceptance
{
    public string RunId { get; }=Guid.NewGuid().ToString("N")[..12];
    private readonly Dictionary<ReceiveScenario,Dictionary<int,int>> counts=Enum.GetValues<ReceiveScenario>().ToDictionary(x=>x,_=>new Dictionary<int,int>());
    private readonly HashSet<string> receipts=[];
    private bool synthetic;
    public IEnumerable<string> TestMessages(ReceiveScenario scenario) => Enumerable.Range(1,20).Select(i=>$"WXPROBE-{RunId}-{scenario}-{i:00}");
    public void Observe(ReceivedObservation observation)
    {
        if (!receipts.Add(observation.ReceiptId)) return;
        var text=observation.RecognitionText.Trim();
        foreach(var scenario in Enum.GetValues<ReceiveScenario>()) {
            var expected=TestMessages(scenario).ToArray();
            int index=Array.IndexOf(expected,text);
            if (index<0) continue;
            if (observation.Origin==ReceiptOrigin.SyntheticNativeLab) synthetic=true;
            counts[scenario][index+1]=counts[scenario].GetValueOrDefault(index+1)+1;
        }
    }
    public ScenarioResult[] Results()=>Enum.GetValues<ReceiveScenario>().Select(s=>new ScenarioResult(s,20,counts[s].Count,20-counts[s].Count,counts[s].Values.Sum(c=>Math.Max(0,c-1)),synthetic)).ToArray();
    public bool HasCompleteRealTokenCoverage => !synthetic && Results().All(x=>x.Missing==0&&x.DuplicateTokens==0);
    // Token coverage alone cannot prove muted settings, source ABI, teardown, or stable WeChat message identity.
    public bool AutomaticAccountingApproved => false;
}
