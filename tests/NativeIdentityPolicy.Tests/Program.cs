using MessageAssistant.Receiving;
int checks=0;void Check(bool ok,string title){if(!ok)throw new Exception("FAIL "+title);checks++;}
Guid session=Guid.NewGuid();var policy=new NativeIdentityPolicy(session);policy.ReplaceGrants([new("one@chatroom",1,1000)]);
var item=new MessageIdentityCandidate(session,"one@chatroom",1,123,1001,0x91a);
Check(policy.Inspect(item with{Session=Guid.NewGuid()},1010)==IdentityDecision.WrongSession,"wrong source session");
Check(policy.Inspect(item with{RoomId="two@chatroom"},1010)==IdentityDecision.NotSelected,"unselected group never accepted");
Check(policy.Inspect(item with{Epoch=2},1010)==IdentityDecision.StaleGrant,"stale scope before decoding body");
Check(policy.Inspect(item with{HasBits=0x1a},1010)==IdentityDecision.MissingIdentity,"unverified field presence");
Check(policy.Inspect(item with{ServerId=0},1010)==IdentityDecision.MissingIdentity,"zero ID not invented");
Check(policy.Inspect(item with{ServerId=ulong.MaxValue},1010)==IdentityDecision.MissingIdentity,"invalid ID range");
Check(policy.Inspect(item with{SentUnix=999},1010)==IdentityDecision.Historical,"pre-start history excluded");
Check(policy.Inspect(item with{SentUnix=1311},1010)==IdentityDecision.FutureClock,"clock skew not interpreted as new message");
Check(policy.Inspect(item,1010)==IdentityDecision.Candidate,"post-start candidate");
Check(policy.Inspect(item,1010)==IdentityDecision.Duplicate,"replayed stable ID candidate is idempotent");
Check(policy.Inspect(item with{ServerId=124},1010)==IdentityDecision.Candidate,"same-content messages may carry independent IDs; no content fingerprint");
policy.ReplaceGrants([]);Check(policy.Inspect(item with{ServerId=125},1010)==IdentityDecision.NotSelected,"close group takes effect for late deliveries");
policy.ReplaceGrants([new("one@chatroom",3,1005)]);Check(policy.Inspect(item with{ServerId=126},1010)==IdentityDecision.StaleGrant,"resume invalidates old queued delivery");
Check(policy.Inspect(item with{Epoch=3,ServerId=126,SentUnix=1004},1010)==IdentityDecision.Historical,"paused-period replay excluded after resume");
Check(policy.Inspect(item with{Epoch=3,ServerId=126,SentUnix=1006},1010)==IdentityDecision.Candidate,"fresh resumed candidate");
policy.ReplaceGrants([new("one@chatroom",3,1005),new("two@chatroom",4,1000)]);Check(policy.Inspect(item with{RoomId="two@chatroom",Epoch=4},1010)==IdentityDecision.Candidate,"group identity scopes ID keys");
Console.WriteLine($"PASS {checks} synthetic metadata identity/grant/history checks; no database, real body or money enabled.");
if(args.Length==1){
 // Replay real metadata only. This does not turn an offline replay into live delivery/history evidence.
 var metadataFile=new FileInfo(args[0]);if(metadataFile.Length>2_000_000)throw new InvalidDataException("Metadata evidence too large");
 var frames=File.ReadLines(args[0]).Where(x=>!string.IsNullOrWhiteSpace(x)).Select(x=>System.Text.Json.JsonDocument.Parse(x)).ToArray();
 try{
  var beginning=frames.Single(x=>x.RootElement.GetProperty("Stage").GetString()=="IdentityWindowStarted").RootElement.GetProperty("Value");
  if(beginning.GetProperty("BodyCaptureEnabled").GetBoolean()||beginning.GetProperty("DatabaseWritesEnabled").GetBoolean()||beginning.GetProperty("MoneyEnabled").GetBoolean())throw new InvalidDataException("Expected metadata-only evidence");
  var metadata=frames.Where(x=>x.RootElement.GetProperty("Stage").GetString()=="IdentityMetadata").Select(x=>x.RootElement).ToArray();
  if(metadata.Length is <1 or >2000)throw new InvalidDataException("Expected bounded metadata observations");
  Guid replaySession=Guid.NewGuid();var candidates=metadata.Select(row=>{var value=row.GetProperty("Value");return new MessageIdentityCandidate(replaySession,TargetPreviewProfile.RoomId,1,ulong.Parse(value.GetProperty("ServerId").GetString()!,System.Globalization.CultureInfo.InvariantCulture),(uint)value.GetProperty("SentAt").GetDateTimeOffset().ToUnixTimeSeconds(),Convert.ToUInt32(value.GetProperty("HasBits").GetString()![2..],16));}).ToArray();
  var replayPolicy=new NativeIdentityPolicy(replaySession);replayPolicy.ReplaceGrants([new(TargetPreviewProfile.RoomId,1,beginning.GetProperty("Since").GetDateTimeOffset().ToUnixTimeSeconds())]);
  for(int n=0;n<candidates.Length;n++)if(replayPolicy.Inspect(candidates[n],metadata[n].GetProperty("At").GetDateTimeOffset().ToUnixTimeSeconds())!=IdentityDecision.Candidate)throw new InvalidDataException("Actual metadata candidate rejected");
  foreach(var candidate in candidates)if(replayPolicy.Inspect(candidate,candidate.SentUnix)!=IdentityDecision.Duplicate)throw new InvalidDataException("Metadata replay was not rejected");
  var historicalPolicy=new NativeIdentityPolicy(replaySession);historicalPolicy.ReplaceGrants([new(TargetPreviewProfile.RoomId,1,(long)candidates.Max(x=>x.SentUnix)+1)]);
  foreach(var candidate in candidates)if(historicalPolicy.Inspect(candidate,candidate.SentUnix)!=IdentityDecision.Historical)throw new InvalidDataException("Earlier metadata entered later-start session");
  Console.WriteLine($"PASS {candidates.Length*3} offline candidate/replay/history checks using {candidates.Length} real metadata records; no live callbacks, body, database or accounting.");
 }finally{foreach(var frame in frames)frame.Dispose();}
}else if(args.Length!=0)throw new ArgumentException("Optional single metadata-only log path required");
