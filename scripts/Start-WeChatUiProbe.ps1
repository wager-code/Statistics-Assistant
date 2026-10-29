$ErrorActionPreference = 'Stop'
$probeRoot = Split-Path -Parent $PSScriptRoot
$probePath = Join-Path $probeRoot 'artifacts\WeChatUiProbe-v0.2\WeChatUiProbe.exe'
if (-not (Test-Path -LiteralPath $probePath)) { throw 'Build/publish WeChatUiProbe first; see docs/WECHAT-UI-PROBE.md.' }
Start-Process -FilePath $probePath -WorkingDirectory (Split-Path -Parent $probePath) -WindowStyle Normal
