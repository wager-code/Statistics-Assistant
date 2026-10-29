// Synthetic ABI lab only. No Windows API calls, injection, hooks, network or WeChat access.
// Uses no CRT/SDK imports so the installed compiler can build this without SDK headers.
typedef void (__stdcall* ReceiveCallback)(int, const char*, int);
static ReceiveCallback receiver = 0;

extern "C" __declspec(dllexport) int __stdcall InitializeLab(ReceiveCallback callback)
{
    receiver = callback;
    return receiver ? 1 : 0;
}
extern "C" __declspec(dllexport) int __stdcall EmitSynthetic(int index)
{
    if (!receiver) return 0;
    static const char other[] = "{\"type\":11046,\"data\":{\"msg\":\"SYNTHETIC_OTHER_ROOM_BODY\",\"room_wxid\":\"other@chatroom\",\"wx_type\":1,\"from_wxid\":\"synthetic-sender\"}}";
    static const char target[] = "{\"type\":11046,\"data\":{\"msg\":\"SYNTHETIC_TARGET_TEXT\",\"room_wxid\":\"test@chatroom\",\"wx_type\":1,\"from_wxid\":\"synthetic-sender\"}}";
    if (index == 0) receiver(1, other, sizeof(other)-1);
    else receiver(1, target, sizeof(target)-1);
    return 1;
}
extern "C" __declspec(dllexport) int __stdcall ShutdownLab()
{
    receiver = 0;
    return 1;
}
