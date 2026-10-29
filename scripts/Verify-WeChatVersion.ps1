param([string]$ExpectedVersion = '4.1.2.17')
$ErrorActionPreference = 'Stop'
if ($ExpectedVersion -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'ExpectedVersion must contain four numeric components.' }

# Read-only process/file metadata. Does not load DLLs, inspect memory, or read chat data.
$versionRows = @()
$metadataErrors = @()
foreach ($wechatProcess in @(Get-Process -Name Weixin,WeChat -ErrorAction SilentlyContinue)) {
    try {
        $exePath = $wechatProcess.MainModule.FileName
        $exeVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exePath).FileVersion
        $loadedWechatModules = @($wechatProcess.Modules | Where-Object ModuleName -In @('Weixin.dll','WeChatWin.dll'))
        $moduleVersions = @($loadedWechatModules | ForEach-Object {
            [System.Diagnostics.FileVersionInfo]::GetVersionInfo($_.FileName).FileVersion
        })
        $versionRows += [pscustomobject]@{
            ProcessId = $wechatProcess.Id
            Executable = $exePath
            ExecutableVersion = $exeVersion
            LoadedClientVersions = $moduleVersions
            ExpectedExecutable = ($exeVersion -eq $ExpectedVersion)
            ExpectedLoadedClient = ($moduleVersions.Count -gt 0 -and @($moduleVersions | Where-Object { $_ -ne $ExpectedVersion }).Count -eq 0)
        }
    } catch {
        $metadataErrors += [pscustomobject]@{ ProcessId = $wechatProcess.Id; HResult = ('0x{0:X8}' -f $_.Exception.HResult) }
    } finally { $wechatProcess.Dispose() }
}
$verified = ($versionRows.Count -gt 0 -and $metadataErrors.Count -eq 0 -and
    @($versionRows | Where-Object { -not $_.ExpectedExecutable }).Count -eq 0 -and
    @($versionRows | Where-Object ExpectedLoadedClient).Count -gt 0)
[pscustomobject]@{
    CheckedAt = [DateTimeOffset]::Now.ToString('o')
    ExpectedVersion = $ExpectedVersion
    RunningVersionVerified = $verified
    ChatReadingVerified = $false
    Processes = $versionRows
    MetadataErrors = $metadataErrors
} | ConvertTo-Json -Depth 6
if (-not $verified) { exit 3 }
exit 0
