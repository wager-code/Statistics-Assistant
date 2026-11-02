param([Parameter(Mandatory)][string]$ApplicationDirectory)
$ErrorActionPreference='Stop';$documentationRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'));$documentationApp=[IO.Path]::GetFullPath($ApplicationDirectory)
if(-not $documentationApp.StartsWith($documentationRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Delivery documentation destination must be an isolated build.'}
& (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory $documentationApp
$documentationFiles=@('USER-ACCEPTANCE-V0.10.md','ARCHITECTURE.md','GROUP-NAMES-LIVE-2026-10-29.md','CONTINUOUS-RECEIVE-LIVE-2026-10-29.md','FEASIBILITY.md','HANDOFF.md','ROADMAP.md','README.md','RELEASE-READINESS.md')
foreach($documentationFile in $documentationFiles){if(-not(Test-Path -LiteralPath (Join-Path $documentationRoot ('docs/'+$documentationFile)))){throw ('Missing delivery document: '+$documentationFile)}}
Copy-Item -LiteralPath (Join-Path $documentationRoot 'README.md') -Destination (Join-Path $documentationApp 'README.md')
Copy-Item -LiteralPath (Join-Path $documentationRoot 'design-qa.md') -Destination (Join-Path $documentationApp 'design-qa.md')
[void](New-Item -ItemType Directory -Path (Join-Path $documentationApp 'docs') -Force)
foreach($documentationFile in $documentationFiles){Copy-Item -LiteralPath (Join-Path $documentationRoot ('docs/'+$documentationFile)) -Destination (Join-Path $documentationApp ('docs/'+$documentationFile))}
[void](New-Item -ItemType Directory -Path (Join-Path $documentationApp 'docs/lottery-knowledge') -Force)
foreach($knowledge in Get-ChildItem -LiteralPath (Join-Path $documentationRoot 'docs/lottery-knowledge') -File -Filter '*.md'){Copy-Item -LiteralPath $knowledge.FullName -Destination (Join-Path $documentationApp ('docs/lottery-knowledge/'+$knowledge.Name))}
[void](New-Item -ItemType Directory -Path (Join-Path $documentationApp 'samples/import') -Force)
foreach($documentationSample in Get-ChildItem -LiteralPath (Join-Path $documentationRoot 'samples/import') -File){Copy-Item -LiteralPath $documentationSample.FullName -Destination (Join-Path $documentationApp ('samples/import/'+$documentationSample.Name))}
