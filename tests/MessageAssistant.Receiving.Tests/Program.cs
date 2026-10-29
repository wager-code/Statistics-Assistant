using System.Text;
using MessageAssistant.Receiving;
int count=0;
void Check(bool yes,string label) { if(!yes) throw new Exception("FAIL "+label); count++; }
byte[] Bytes(string text)=>Encoding.UTF8.GetBytes(text);
var session=new ReceiveSession();
bool rejected=false;try{session.Authorize("synthetic@chatroom","测试群",false,ReceiptOrigin.SyntheticNativeLab);}catch(InvalidOperationException){rejected=true;}
Check(rejected,"explicit consent");
rejected=false;try{session.Authorize("测试群","测试群",true,ReceiptOrigin.SyntheticNativeLab);}catch(ArgumentException){rejected=true;}
Check(rejected,"exact room identity");
var lease=session.Authorize("synthetic@chatroom","测试群",true,ReceiptOrigin.SyntheticNativeLab);
var at=DateTimeOffset.Now;
var first=session.Accept(lease,1,lease.RoomId,Bytes("wxid_synthetic:\n07.19各20米"),at);
Check(first.Decision==ReceiptDecision.Accepted&&first.Observation!.Result.Items.Length==2,"native raw through existing recognizer");
Check(first.Observation!.RawText.StartsWith("wxid_synthetic:")&&first.Observation.RecognitionText=="07.19各20米","raw preserved and recognition view separated");
Check(first.Observation.Origin==ReceiptOrigin.SyntheticNativeLab&&!first.Observation.AutomaticAccountingEligible&&first.Observation.SentAt is null,"provenance and time/accounting limits");
var corrected=session.Review(lease,1,MessageAssistant.Core.ReviewStatus.Corrected,"人工号码","07 19","30");
Check(corrected.Result.Items.All(x=>x.Amount==30)&&corrected.Automatic.Items.All(x=>x.Amount==20)&&corrected.RawText==first.Observation.RawText&&!corrected.AutomaticAccountingEligible,"review retains automatic/raw/provenance and money quarantine");
Check(session.Accept(lease,1,lease.RoomId,Bytes(first.Observation.RawText),at).Decision==ReceiptDecision.DuplicateDelivery,"poll retry idempotent");
Check(session.Accept(lease,2,lease.RoomId,Bytes(first.Observation.RawText),at).Decision==ReceiptDecision.Accepted,"same content distinct native observation kept");
Check(session.Accept(lease,3,"other@chatroom",new byte[]{255},at).Decision==ReceiptDecision.WrongRoom,"other source rejected before UTF8 body decode");
Check(session.Accept(lease,3,lease.RoomId,new byte[]{255},at).Decision==ReceiptDecision.Invalid,"strict UTF8");
Check(session.Accept(lease,4,lease.RoomId,Bytes("普通消息"),at).Observation!.Result.IsRecognized==false&&session.MissingObservations==1,"unknown retained and missing sequence exposed");
session.Pause(); Check(session.Accept(lease,5,lease.RoomId,Bytes("07/20"),at).Decision==ReceiptDecision.NotAuthorized,"pause blocks late read");
var next=session.Resume(lease);
Check(session.Accept(lease,5,lease.RoomId,Bytes("07/20"),at).Decision==ReceiptDecision.NotAuthorized,"resume epoch invalidates old work");
Check(session.Accept(next,5,next.RoomId,Bytes("07/20"),at).Decision==ReceiptDecision.Accepted,"resumed current lease");
Check(session.Accept(next,5,next.RoomId,Bytes("19/50"),at).Decision==ReceiptDecision.IdentityConflict&&!session.IsCurrent(next),"same identity conflicting text fails closed");
session.Revoke(); Check(session.Snapshot().Length==0&&!session.IsCurrent(next),"revoke clears memory");
lease=session.Authorize("synthetic@chatroom","测试群",true,ReceiptOrigin.SyntheticNativeLab);
for(ulong i=1;i<=ReceiveSession.Capacity;i++) session.Accept(lease,i,lease.RoomId,Bytes("07/20"),at);
Check(session.Accept(lease,2001,lease.RoomId,Bytes("07/20"),at).Decision==ReceiptDecision.CapacityReached,"bounded inbox stops instead of silently evicting");
var acceptance=new ReceiveAcceptance(); var testSession=new ReceiveSession(); var testLease=testSession.Authorize("synthetic@chatroom","测试群",true,ReceiptOrigin.SyntheticNativeLab);
ulong seq=0;
foreach(var scenario in Enum.GetValues<ReceiveScenario>()) foreach(var line in acceptance.TestMessages(scenario)) {
 var observation=testSession.Accept(testLease,++seq,testLease.RoomId,Bytes(line),at).Observation!; acceptance.Observe(observation); acceptance.Observe(observation);
}
Check(acceptance.Results().All(x=>x.Missing==0&&x.DuplicateTokens==0),"numbered 60-message checker and poll idempotence");
Check(!acceptance.HasCompleteRealTokenCoverage&&!acceptance.AutomaticAccountingApproved,"synthetic 60 of 60 cannot masquerade as real test");
var repeated=testSession.Accept(testLease,++seq,testLease.RoomId,Bytes(acceptance.TestMessages(ReceiveScenario.Normal).First()),at).Observation!; acceptance.Observe(repeated);
Check(acceptance.Results().Single(x=>x.Scenario==ReceiveScenario.Normal).DuplicateTokens==1,"duplicate token from separate observation reported");
var fixture=new byte[NativeSnapshotReader.Size];
void U32(int offset,uint value)=>System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(fixture.AsSpan(offset,4),value);
void U64(int offset,ulong value)=>System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(fixture.AsSpan(offset,8),value);
U32(0,0x57585231);U32(4,1);U32(108,1);U32(112,0x57585231);U32(116,1);U64(64,1);U64(9128,1);
var fakeBody=Bytes("07/20");U32(9128+20,(uint)fakeBody.Length);Bytes("synthetic@chatroom").CopyTo(fixture,9128+24);fakeBody.CopyTo(fixture,9128+280);
var fixtureSession=new ReceiveSession();var fixtureLease=fixtureSession.Authorize("synthetic@chatroom","测试群",true,ReceiptOrigin.SyntheticNativeLab);
Check(NativeSnapshotReader.ReadSyntheticFixture(fixture,fixtureSession,fixtureLease,at).Single().Decision==ReceiptDecision.Accepted,"x64 snapshot ABI decoded");
U32(108,0);rejected=false;try{NativeSnapshotReader.ReadSyntheticFixture(fixture,fixtureSession,fixtureLease,at);}catch(InvalidDataException){rejected=true;}
Check(rejected,"unmarked real-looking dump not importable as synthetic");U32(108,1);
U64(64,ulong.MaxValue);rejected=false;try{NativeSnapshotReader.ReadSyntheticFixture(fixture,fixtureSession,fixtureLease,at);}catch(InvalidDataException){rejected=true;}
Check(rejected,"bounded snapshot sequence cannot wrap parser loop");
if(args.Length==1) {
 var nativeFixture=File.ReadAllBytes(args[0]);var nativeSession=new ReceiveSession();var nativeLease=nativeSession.Authorize("synthetic@chatroom","测试群",true,ReceiptOrigin.SyntheticNativeLab);
 var nativeResults=NativeSnapshotReader.ReadSyntheticFixture(nativeFixture,nativeSession,nativeLease,at);
 Check(nativeResults.Length==32&&nativeResults.All(x=>x.Decision==ReceiptDecision.Accepted),"actual own C++ snapshot into C# session");
 Check(nativeSession.MissingObservations==12&&nativeSession.Snapshot().Count(x=>x.Result.IsRecognized)==30&&nativeSession.Snapshot().All(x=>!x.AutomaticAccountingEligible),"ring gap and recognition/accounting invariants across native boundary");
}
// Synthetic pipe frames only; NativeResearch here exercises source gates, never a real client.
var pipeSession=new ReceiveSession();var pipeLease=pipeSession.Authorize(TargetPreviewProfile.RoomId,"测试群",true,ReceiptOrigin.NativeResearch);
System.Text.Json.JsonElement Frame(ulong number,long frameEpoch,string room,string encoded)=>System.Text.Json.JsonSerializer.SerializeToElement(new{Sequence=number,Epoch=frameEpoch,RoomId=room,RawBase64=encoded,ObservedAt=at});
string encoded=Convert.ToBase64String(Bytes("wxid_synthetic:\n07.19各20米"));
Check(PreviewFrameGate.Accept(Frame(1,pipeLease.Epoch,"other@chatroom","!bad!"),pipeSession,pipeLease).Decision==ReceiptDecision.WrongRoom,"pipe route gate before body decoder");
Check(PreviewFrameGate.Accept(Frame(1,pipeLease.Epoch+1,pipeLease.RoomId,"!bad!"),pipeSession,pipeLease).Decision==ReceiptDecision.NotAuthorized,"pipe epoch gate before body decoder");
Check(PreviewFrameGate.Accept(Frame(1,pipeLease.Epoch,pipeLease.RoomId,encoded),pipeSession,pipeLease).Observation!.RawText.StartsWith("wxid_synthetic:")&&pipeSession.Snapshot().Single().Result.Items.Length==2,"pipe raw preservation and existing recognition");
Check(PreviewFrameGate.Accept(Frame(1,pipeLease.Epoch,pipeLease.RoomId,encoded),pipeSession,pipeLease).Decision==ReceiptDecision.DuplicateDelivery&&PreviewFrameGate.Accept(Frame(2,pipeLease.Epoch,pipeLease.RoomId,encoded),pipeSession,pipeLease).Decision==ReceiptDecision.Accepted,"pipe retry idempotence and distinct same-body observations");
pipeSession.Pause();Check(PreviewFrameGate.Accept(Frame(3,pipeLease.Epoch,pipeLease.RoomId,encoded),pipeSession,pipeLease).Decision==ReceiptDecision.NotAuthorized,"pipe pause rejects in-flight frame");
var pipeNext=pipeSession.Resume(pipeLease);
Check(PreviewFrameGate.Accept(Frame(3,pipeLease.Epoch,pipeLease.RoomId,encoded),pipeSession,pipeNext).Decision==ReceiptDecision.NotAuthorized,"pipe resume rejects old native epoch");
Check(PreviewFrameGate.Accept(Frame(3,pipeNext.Epoch,pipeNext.RoomId,new string('A',5464)),pipeSession,pipeNext).Decision==ReceiptDecision.Invalid&&PreviewFrameGate.Accept(Frame(3,pipeNext.Epoch,pipeNext.RoomId,"!"),pipeSession,pipeNext).Decision==ReceiptDecision.Invalid,"pipe bounds and malformed base64 fail closed");
Check(PreviewFrameGate.Accept(Frame(3,pipeNext.Epoch,pipeNext.RoomId,Convert.ToBase64String(new byte[]{255})),pipeSession,pipeNext).Decision==ReceiptDecision.Invalid,"pipe invalid UTF8 rejected");
var ordinary=PreviewFrameGate.Accept(Frame(3,pipeNext.Epoch,pipeNext.RoomId,Convert.ToBase64String(Bytes("合成普通消息"))),pipeSession,pipeNext).Observation!;
Check(!ordinary.Result.IsRecognized&&!ordinary.AutomaticAccountingEligible&&ordinary.WeChatMessageId is null,"pipe ordinary text retained unclassified without invented identity or automatic money");
Check(PreviewFrameGate.Accept(Frame(1,fixtureLease.Epoch,fixtureLease.RoomId,encoded),fixtureSession,fixtureLease).Decision==ReceiptDecision.NotAuthorized,"synthetic source cannot be promoted by live pipe gate");
pipeSession.Revoke();Check(PreviewFrameGate.Accept(Frame(4,pipeNext.Epoch,pipeNext.RoomId,encoded),pipeSession,pipeNext).Decision==ReceiptDecision.NotAuthorized&&pipeSession.Snapshot().Length==0,"pipe revoke clears and rejects late frame");
Console.WriteLine($"PASS {count} synthetic receipt/session/acceptance checks. No WeChat or real token coverage claimed.");
