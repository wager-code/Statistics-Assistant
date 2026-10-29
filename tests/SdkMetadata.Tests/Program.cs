using System.Text;
using HookSdkConnectionProbe;
int checks = 0;
void Check(bool value) { if (!value) throw new Exception("Synthetic SDK metadata check failed."); checks++; }
byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
var frame = Bytes("{\"type\":11024,\"data\":{\"pid\":123,\"ignored\":\"SYNTHETIC_PRIVATE_SENTINEL\"}}");
Check(SdkMetadataDecoder.Envelope(frame, out var type, out var start, out var size) && type == 11024);
Check(SdkMetadataDecoder.ProcessId(frame.AsSpan(start,size)) == 123);
Check(SdkMetadataDecoder.ProcessId(Bytes("{\"pid\":123,\"pid\":456}")) == null);
Check(!SdkMetadataDecoder.Envelope(Bytes("{\"type\":1,\"type\":2,\"data\":{}}"),out _,out _,out _));
Check(!SdkMetadataDecoder.Envelope(Bytes("{\"type\":1,\"data\":{},\"data\":{}}"),out _,out _,out _));
Check(!SdkMetadataDecoder.Envelope(Bytes("{\"type\":1,\"data\":{}}{}"),out _,out _,out _));
Check(SdkMetadataDecoder.TrimTerminator(new byte[]{1,2,0,0}).SequenceEqual(new byte[]{1,2}));
Check(SdkMetadataDecoder.TrimTerminator(new byte[]{1,0,2}).SequenceEqual(new byte[]{1,0,2}));
var groups = Bytes("[{\"nickname\":\"Other\",\"wxid\":\"other@chatroom\"},{\"wxid\":\"test@chatroom\",\"nickname\":\"测试群\",\"member_list\":[\"SYNTHETIC_IGNORED\"]}]");
var resolved = SdkMetadataDecoder.ResolveGroup(groups,"测试群");
Check(resolved.Matches == 1 && resolved.RoomId == "test@chatroom");
Check(SdkMetadataDecoder.ResolveGroup(groups,"测试").Matches == 0);
var duplicate = SdkMetadataDecoder.ResolveGroup(Bytes("[{\"nickname\":\"N\",\"wxid\":\"a@chatroom\"},{\"nickname\":\"N\",\"wxid\":\"b@chatroom\"}]"),"N");
Check(duplicate.Matches == 2 && duplicate.RoomId == null);
Check(SdkMetadataDecoder.ResolveGroup(Bytes("[{\"nickname\":\"N\",\"nickname\":\"N\",\"wxid\":\"a@chatroom\"}]"),"N").Matches == 0);
Check(SdkMetadataDecoder.IsTargetText(Bytes("{\"msg\":\"SYNTHETIC_BODY\",\"wx_type\":1,\"room_wxid\":\"test@chatroom\"}"),"test@chatroom"));
Check(!SdkMetadataDecoder.IsTargetText(Bytes("{\"msg\":{},\"wx_type\":1,\"room_wxid\":\"other@chatroom\"}"),"test@chatroom"));
Check(!SdkMetadataDecoder.IsTargetText(Bytes("{\"wx_type\":1,\"room_wxid\":\"test@chatroom\",\"room_wxid\":\"other@chatroom\"}"),"test@chatroom"));
var attachment = new MetadataAttachment(new[] { "--synthetic", "unused", "unused", "123", "0", "unused", "测试群", "unused", "unused" });
Check(attachment.CopiedMetadataFrames == 0);
attachment.Receive(0, IntPtr.Zero, 2);
Check(attachment.CopiedMetadataFrames == 0);
var packet = Bytes("{\"type\":99999,\"data\":{}}");
var pointer = System.Runtime.InteropServices.Marshal.AllocHGlobal(packet.Length);
try
{
 System.Runtime.InteropServices.Marshal.Copy(packet,0,pointer,packet.Length);
 attachment.Receive(0,pointer,packet.Length);
 Check(attachment.CopiedMetadataFrames == 1);
}
finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(pointer); }
Console.WriteLine($"PASS {checks} synthetic routing-only checks. No SDK loaded, no real message body read.");
