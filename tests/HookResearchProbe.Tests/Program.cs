using System.Runtime.InteropServices;
using System.Text;
using HookResearchProbe;

int passed = 0;
void Check(bool value, string label) { if (!value) throw new Exception("FAIL " + label); passed++; }
CallbackResult Decode(string json) => CallbackDecoder.Decode(Encoding.UTF8.GetBytes(json), "test@chatroom", true);
string Frame(string room = "test@chatroom", string body = "synthetic", int type = 11046) =>
    System.Text.Json.JsonSerializer.Serialize(new { type, data = new { msg = body, room_wxid = room, wx_type = 1, from_wxid = "synthetic-sender" } });
Check(Decode(Frame()).Status == CallbackStatus.TargetText, "documented synthetic frame");
var accepted = Decode(Frame(body: "07.19各20米"));
Check(accepted.Message?.RawText == "07.19各20米" && accepted.Message.Synthetic, "original text and synthetic provenance");
Check(accepted.Message?.WeChatMessageId == null, "do not invent server message identity");
var other = Decode(Frame("other@chatroom", "SYNTHETIC_PRIVATE_SENTINEL"));
Check(other.Status == CallbackStatus.OtherRoom && other.Message == null && !other.BodyMaterialized, "other room body not materialized");
Check(Decode(Frame("test2@chatroom")).Status == CallbackStatus.OtherRoom, "exact group identity, no prefix matching");
Check(Decode(Frame(type: 11047)).Status == CallbackStatus.Unsupported, "unsupported event kept out of text parser");
Check(Decode("{\"type\":11046,\"type\":11046,\"data\":{}}").Status == CallbackStatus.Invalid, "duplicate envelope type");
Check(Decode("{\"type\":11046,\"data\":{},\"data\":{}}").Status == CallbackStatus.Invalid, "duplicate data object");
Check(Decode(Frame().Replace("\"room_wxid\":", "\"room_wxid\":\"other@chatroom\",\"room_wxid\":" )).Status == CallbackStatus.Invalid, "duplicate routing metadata");
Check(Decode(Frame() + "{}").Status == CallbackStatus.Invalid, "multiple JSON roots");
Check(Decode(Frame()[..^1]).Status == CallbackStatus.Invalid, "partial frame rejected");
Check(Decode(Frame().Replace("\"msg\":\"synthetic\"", "\"msg\":{}" )).Status == CallbackStatus.Invalid, "non-string body rejected");
Check(Decode(Frame()[..^1] + ",\"unknown\":{\"msg\":\"wrong\",\"from_wxid\":\"wrong\"}}").Message?.RawText == "synthetic", "unknown sibling cannot override authorized data body");
Check(Decode(Frame().Replace("\"msg\":\"synthetic\"", "\"msg\":\"first\",\"msg\":\"second\"" )).Status == CallbackStatus.Invalid, "duplicate body rejected before materialization");
Check(!Decode(Frame().Replace("\"wx_type\":1", "\"wx_type\":2")).BodyMaterialized, "unsupported payload type never materializes body");
Check(Decode(Frame(body: " ")).Status == CallbackStatus.Invalid, "empty target text rejected");
Check(Decode(Frame(body: new string('x', 32769))).Status == CallbackStatus.Invalid, "oversized text rejected");
Check(CallbackDecoder.Decode(new byte[CallbackDecoder.MaxFrameBytes+1], "test@chatroom", true).Status == CallbackStatus.Invalid, "bounded native frame");
var session = new CallbackSession();
bool consentRejected = false;
try { session.Authorize("test@chatroom", false, true); } catch (InvalidOperationException) { consentRejected = true; }
Check(consentRejected, "explicit consent required");
bool nameRejected = false;
try { session.Authorize("测试群", true, true); } catch (ArgumentException) { nameRejected = true; }
Check(nameRejected, "group name cannot masquerade as exact group ID");
var lease = session.Authorize("test@chatroom", true, true);
Check(session.Read(lease, Encoding.UTF8.GetBytes(Frame())).Status == CallbackStatus.TargetText, "authorized read");
session.Revoke();
Check(session.Read(lease, Encoding.UTF8.GetBytes(Frame())).Status == CallbackStatus.NotAuthorized, "revoke rejects late callback");
var next = session.Authorize("other@chatroom", true, true);
Check(session.Read(lease, Encoding.UTF8.GetBytes(Frame())).Status == CallbackStatus.NotAuthorized, "target change invalidates prior lease");
Check(session.Read(next, Encoding.UTF8.GetBytes(Frame())).Status == CallbackStatus.OtherRoom, "new group does not accept old group body");

if (args.Length == 1)
{
    var library = NativeLibrary.Load(Path.GetFullPath(args[0]));
    try
    {
        var initialize = Marshal.GetDelegateForFunctionPointer<Initialize>(NativeLibrary.GetExport(library, "InitializeLab"));
        var nativeMetadata = BinaryInspection.Inspect(args[0]);
        Check(nativeMetadata.Architecture == "Amd64" && !nativeMetadata.KnownSdkBlob, "native lab binary is x64 and is not a vendor SDK");
        var emit = Marshal.GetDelegateForFunctionPointer<Emit>(NativeLibrary.GetExport(library, "EmitSynthetic"));
        var shutdown = Marshal.GetDelegateForFunctionPointer<Shutdown>(NativeLibrary.GetExport(library, "ShutdownLab"));
        var nativeSession = new CallbackSession();
        var nativeLease = nativeSession.Authorize("test@chatroom", true, true);
        var observations = new List<CallbackResult>();
        int failures = 0;
        Receive receive = (client, pointer, length) =>
        {
            try
            {
                if (pointer == IntPtr.Zero || length <= 0 || length > CallbackDecoder.MaxFrameBytes) { failures++; return; }
                var bytes = new byte[length]; Marshal.Copy(pointer, bytes, 0, length);
                observations.Add(nativeSession.Read(nativeLease, bytes));
            }
            catch { failures++; } // Do not unwind a managed exception across the native callback boundary.
        };
        Check(initialize(receive) == 1, "native callback registered");
        emit(0); emit(1); emit(1);
        Check(failures == 0 && observations.Count == 3, "native-to-managed callback length and lifetime");
        Check(observations[0].Status == CallbackStatus.OtherRoom && !observations[0].BodyMaterialized, "native other-room body excluded");
        Check(observations.Count(o => o.Status == CallbackStatus.TargetText) == 2, "identical deliveries are not silently content-deduplicated");
        Check(shutdown() == 1 && emit(1) == 0, "native callback disabled before unloading");
        GC.KeepAlive(receive);
    }
    finally { NativeLibrary.Free(library); }
}
Console.WriteLine($"PASS {passed} research checks. Synthetic fixtures only; no injection or WeChat message reception.");

[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Receive(int client, IntPtr data, int length);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Initialize(Receive receive);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Emit(int index);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Shutdown();
