# Process-only startup smoke test. Does NOT grant access or read notification payloads.
$ErrorActionPreference = 'Stop'
$projectPath = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$exePath = Join-Path $projectPath 'src\NotificationProbe\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\NotificationProbe.exe'
$probeProcess = $null
try {
    $probeProcess = Start-Process -FilePath $exePath -WindowStyle Hidden -PassThru
    $idle = $probeProcess.WaitForInputIdle(10000)
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        $probeProcess.Refresh()
        if ($probeProcess.HasExited) { throw "Probe exited during startup: $($probeProcess.ExitCode)" }
        if ($probeProcess.MainWindowTitle -like 'NotificationProbe*') { break }
        Start-Sleep -Milliseconds 250
    }
    $result = [ordered]@{
        CheckedAt = (Get-Date).ToString('o')
        ProcessId = $probeProcess.Id
        InputIdle = $idle
        Responding = $probeProcess.Responding
        HasWindow = ($probeProcess.MainWindowHandle -ne [IntPtr]::Zero)
        Title = $probeProcess.MainWindowTitle
        NotificationAccessRequested = $false
        Note = 'Process smoke only; no UI screenshot, package deployment or real notification integration validation.'
    }
    $logPath = Join-Path $projectPath 'artifacts\logs'
    New-Item -ItemType Directory -Path $logPath -Force | Out-Null
    $result | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $logPath 'startup-smoke.json') -Encoding UTF8
    $result | ConvertTo-Json
    if (-not $result.Responding -or -not $result.HasWindow -or $result.Title -notlike 'NotificationProbe*') {
        throw 'Expected responsive probe window not observed.'
    }
} finally {
    # Only the process launched above is stopped; no existing apps are touched.
    if ($probeProcess -and -not $probeProcess.HasExited) { Stop-Process -Id $probeProcess.Id }
}
