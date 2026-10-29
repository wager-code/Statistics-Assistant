# Run with Windows PowerShell 5.1, not PowerShell 7 (the Appx module needs Windows PowerShell).
param([switch]$Launch,[string]$InstallDirectory)
$ErrorActionPreference = 'Stop'
$projectPath = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$outputPath = Join-Path $projectPath 'src\NotificationProbe\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64'
if ($InstallDirectory) { $outputPath = [IO.Path]::GetFullPath($InstallDirectory) }
$manifestPath = Join-Path $outputPath 'AppxManifest.xml'
if (-not (Test-Path $manifestPath)) { throw 'Build the Release probe first.' }
# Never enable developer mode or modify certificate trust automatically.
Add-AppxPackage -Register $manifestPath -ExternalLocation $outputPath -ErrorAction Stop
$package = Get-AppxPackage -Name Personal.NotificationProbe.ReadOnly
if (-not $package) { throw 'Package registration was not confirmed.' }
$package | Select-Object Name,PackageFullName,Status
if ($Launch) {
    & (Join-Path $PSScriptRoot 'Start-Probe.ps1')
}
