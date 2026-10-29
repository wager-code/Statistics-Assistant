$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    & dotnet run --project tests\MessageAssistant.Tests -c Release --packages .\packages
    if ($LASTEXITCODE -ne 0) { throw 'Assistant parser/storage tests failed.' }
} finally { Pop-Location }
