$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Read-SharedProbeReport.ps1')
$researchRoot = Split-Path -Parent $PSScriptRoot
$fixtureDirectory = Join-Path $researchRoot 'artifacts\HookSdkOutcomeTests'
[void](New-Item -ItemType Directory -Path $fixtureDirectory -Force)
$fixturePath = Join-Path $fixtureDirectory ('shared-' + [Guid]::NewGuid().ToString('N') + '.jsonl')
$writer = [IO.FileStream]::new($fixturePath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
try {
 $bytes = [Text.Encoding]::UTF8.GetBytes('{"Stage":"SyntheticReady"}')
 $writer.Write($bytes); $writer.Flush()
 $exclusiveReadRejected = $false
 try { [void][IO.File]::ReadAllText($fixturePath) } catch [IO.IOException] { $exclusiveReadRejected = $true }
 if (-not $exclusiveReadRejected) { throw 'Expected to reproduce Windows reader/writer sharing conflict.' }
 $text = Read-SharedProbeReport -Path $fixturePath
 if (($text | ConvertFrom-Json).Stage -ne 'SyntheticReady') { throw 'Shared report reader failed.' }
} finally { $writer.Dispose() }
Write-Output 'PASS shared-report regression: original conflict reproduced, live-writer compatible read passed. No SDK loaded.'
