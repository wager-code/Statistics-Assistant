using System.Reflection.PortableExecutable;

namespace HookResearchProbe;

public sealed record OpenHookReadiness(bool SourceVersionMatches, bool ArchitectureMatches,
    bool AutomaticAttachmentAllowed, string Blocker);

public static class OpenHookCompatibility
{
    public const string SourceVersion = "4.1.10.27";
    public const string SourceCommit = "713ec7d6f01d858e067a623c9bf2cda64d0d3e19";
    public const string Repository = "https://github.com/mosheng20205/WechatHook4.1.10.27";
    public static OpenHookReadiness Assess(string? version, string architecture) => new(
        version == SourceVersion, architecture == "Amd64", false,
        version != SourceVersion ? "SourceVersionMismatch" : architecture != "Amd64" ? "SourceArchitectureMismatch" :
        "LocalFingerprintAbiGroupFilterAndRecoveryNotVerified");

    public static object Inspect(string path)
    {
        var binary = BinaryInspection.Inspect(path);
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var pe = new PEReader(stream);
        return new
        {
            Mode = "ReadOnlyOpenHookSourceComparison", Binary = binary,
            SourceVersion, SourceCommit, Repository,
            Readiness = Assess(binary.Version, binary.Architecture),
            // The same RVA being file-backed in another version does not establish the same function or ABI.
            SourceReceiveEntry = BinaryInspection.InspectRva(pe.PEHeaders, 0x16D5180),
            SourceAddMsgVtable = BinaryInspection.InspectRva(pe.PEHeaders, 0x83DF408),
            LicenseForNativeSourceConfirmed = false, SourceFiltersBeforeBodyCopy = false,
            NativeCodeLoaded = false, InjectionAttempted = false, RealWeChatReceptionVerified = false
        };
    }
}
