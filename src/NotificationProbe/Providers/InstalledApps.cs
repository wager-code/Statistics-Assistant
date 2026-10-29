using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace NotificationProbe.Providers;

public sealed record InstalledApp(string Name, string AppID)
{
    public override string ToString() => $"{Name} — {AppID}";
}

public static class InstalledApps
{
    // Get-StartApps reads Start menu identities, never notification payloads or WeChat files.
    public static async Task<InstalledApp[]> LoadAsync()
    {
        const string script = "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; @(Get-StartApps | Sort-Object Name | Select-Object Name,AppID) | ConvertTo-Json -Compress";
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8
            }
        };
        process.Start();
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw new TimeoutException("Start menu lookup timed out."); }
        await errors; // Drain but do not log user-specific diagnostics.
        if (process.ExitCode != 0) throw new InvalidOperationException("Start menu lookup failed.");
        var json = await output;
        return JsonSerializer.Deserialize<InstalledApp[]>(json.TrimStart('\uFEFF')) ?? [];
    }
}
