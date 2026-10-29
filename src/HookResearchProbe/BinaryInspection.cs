using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace HookResearchProbe;

public sealed record EntryInspection(int Rva, string? Section, bool ExecutableSection, bool FileBacked);
public sealed record BinaryReport(string FileName, string? Version, string Architecture, string Sha256,
    string GitBlobSha1, bool KnownSdkBlob, EntryInspection[] CandidateEntries);

public static class BinaryInspection
{
    public static readonly int[] CandidateLoaderRvas = [0xB080, 0xCC10, 0xAF90, 0xC540, 0xC680, 0xCB80, 0xB750];
    public static BinaryReport Inspect(string path)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var sha256 = Convert.ToHexString(SHA256.HashData(file));
        file.Position = 0;
        using var blob = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        blob.AppendData(Encoding.ASCII.GetBytes($"blob {file.Length}\0"));
        var buffer = new byte[65536];
        int count;
        while ((count = file.Read(buffer)) != 0) blob.AppendData(buffer.AsSpan(0, count));
        var gitSha = Convert.ToHexString(blob.GetHashAndReset()).ToLowerInvariant();
        file.Position = 0;
        using var pe = new PEReader(file, PEStreamOptions.LeaveOpen);
        if (pe.PEHeaders.PEHeader == null) throw new BadImageFormatException("No PE image header.");
        var loader = gitSha == "d84708a3e9306c4118575d7155fd8d8acde78281";
        var helper = gitSha == "3274d71e1008a9c1f79158603a96dbb9e6f045c8";
        var entries = loader ? CandidateLoaderRvas.Select(rva => InspectRva(pe.PEHeaders, rva)).ToArray() : [];
        return new(Path.GetFileName(path), FileVersionInfo.GetVersionInfo(path).FileVersion,
            pe.PEHeaders.CoffHeader.Machine.ToString(), sha256, gitSha, loader || helper, entries);
    }

    public static EntryInspection InspectRva(PEHeaders headers, int rva)
    {
        foreach (var section in headers.SectionHeaders)
        {
            long delta = (long)rva - section.VirtualAddress;
            if (delta < 0 || delta >= Math.Max(section.VirtualSize, section.SizeOfRawData)) continue;
            return new(rva, section.Name,
                (section.SectionCharacteristics & SectionCharacteristics.MemExecute) != 0,
                delta < section.SizeOfRawData);
        }
        return new(rva, null, false, false);
    }
}
