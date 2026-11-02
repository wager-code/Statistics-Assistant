namespace MessageAssistant.Receiving;

// Controlled routing result, not an assertion of body reception or complete delivery.
public static class TargetPreviewProfile
{
    public const string RoomId="10000000000@chatroom";
    public const string GroupName="测试群";
    public const uint ConsentMarker=0x50525631;
    public const int DurationSeconds=90;
}
