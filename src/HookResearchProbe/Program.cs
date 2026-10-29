using System.Text.Json;
using HookResearchProbe;

if (args.Length == 2 && args[0] == "--open-hook-preflight")
{
    try
    {
        Console.WriteLine(JsonSerializer.Serialize(OpenHookCompatibility.Inspect(args[1]), new JsonSerializerOptions { WriteIndented = true }));
        return 3; // This source profile has no locally verified native ABI, even if its version matches.
    }
    catch (Exception ex) { Console.Error.WriteLine($"Open-hook preflight failed: 0x{ex.HResult:X8}"); return 4; }
}

if (args.Length != 3)
{
    Console.Error.WriteLine("Read-only usage: HookResearchProbe <Loader.dll> <Helper.dll> <Weixin.dll>");
    return 2;
}
try
{
    var loader = BinaryInspection.Inspect(args[0]);
    var helper = BinaryInspection.Inspect(args[1]);
    var wechat = BinaryInspection.Inspect(args[2]);
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        Mode = "ReadOnlyBinaryInspection", CheckedAt = DateTimeOffset.Now,
        Loader = loader, Helper = helper, WeChat = wechat,
        NativeAbiVerified = false, SdkInitializationUnderstood = false,
        Injected = false, WeChatMessageReadVerified = false,
        Unresolved = new[] { "Protected loader entries are not file-backed; public RVAs are not validated ABI.",
            "Public wrapper uses an unexplained shared-memory marker; it has not been reproduced.",
            "Exact test-group ID and native filtering boundary are not yet verified." }
    }, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Binary inspection failed: 0x{ex.HResult:X8}");
    return 3;
}
