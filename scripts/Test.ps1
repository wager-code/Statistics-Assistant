$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    & dotnet run --project tests\NotificationProbe.Core.Tests -c Release --packages .\packages
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic core tests failed.' }
} finally { Pop-Location }
