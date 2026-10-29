using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WeChatUiProbe;

// UI runtime identities are observations, not durable WeChat message IDs.
internal sealed class ObservationTracker
{
    private readonly HashSet<string> seen = [];
    public bool Accept(int[] runtimeId, string className, string text)
    {
        if (runtimeId.Length == 0) throw new InvalidOperationException("Missing UI runtime identity.");
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { runtimeId, className, text }))));
        if (seen.Contains(key)) return false;
        if (seen.Count >= 10000) throw new InvalidOperationException("Observation limit reached.");
        return seen.Add(key);
    }
}
