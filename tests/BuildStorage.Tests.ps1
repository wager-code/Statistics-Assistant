$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../scripts/Build-Storage.ps1')
$fixture=Assert-BuildStoragePath (Join-Path (Resolve-BuildOutput Verification) 'storage-policy')
$marker=Join-Path $fixture '.storage-test-owner'
if(Test-Path -LiteralPath $fixture){throw 'Previous storage test fixture retained; inspect before reuse.'}
[void](New-Item -ItemType Directory -Path $fixture)
[IO.File]::WriteAllText($marker,'synthetic storage policy fixture')
$results=[Collections.Generic.List[object]]::new()
function Check([string]$Name,[scriptblock]$Body){& $Body;$results.Add([pscustomobject]@{Test=$Name;Success=$true})}
function Refused([scriptblock]$Body){$rejected=$false;try{& $Body|Out-Null}catch{$rejected=$true};if(-not $rejected){throw 'Expected refusal.'}}
function CaseFolder([string]$Name){$path=Join-Path $fixture $Name;[void](New-Item -ItemType Directory -Path $path);[IO.File]::WriteAllText((Join-Path $path '.package-output-owner'),'MessageAssistant package build');return $path}
function PackageFixture([string]$Path){[IO.File]::WriteAllText((Join-Path $Path 'final.exe'),'synthetic package');[IO.File]::WriteAllText((Join-Path $Path 'payload.zip'),'synthetic intermediate');[pscustomobject]@{Success=$true;Installer=(Join-Path $Path 'final.exe');Sha256=(Get-FileHash (Join-Path $Path 'final.exe')).Hash;Payload=(Join-Path $Path 'payload.zip')}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $Path 'build-report.json')}
Check 'five fixed output roles' {foreach($role in @('Native','Client','Installer','Msix','Verification')){if((Resolve-BuildOutput $role)-ne (Resolve-BuildOutput $role)){throw 'Unstable default output.'}}}
Check 'output escape refused' {Refused {Assert-BuildStoragePath '../outside'}}
Check 'overlapping output roles refused' {Refused {Assert-SeparateBuildOutputs @($fixture,$fixture+'/child')}}
Check 'trailing separator aliases refused' {Refused {Assert-SeparateBuildOutputs @($fixture,$fixture+'/')}}
Check 'unmarked files preserved' {$p=Join-Path $fixture 'unmarked';[void](New-Item -ItemType Directory -Path $p);[IO.File]::WriteAllText((Join-Path $p 'keep.txt'),'keep');Refused {Remove-GeneratedChildren $p @('keep.txt') '.package-output-owner' 'MessageAssistant package build'};if(-not(Test-Path (Join-Path $p 'keep.txt'))){throw 'Unmarked file lost.'}}
Check 'foreign owner preserved' {$p=CaseFolder 'foreign';[IO.File]::WriteAllText((Join-Path $p '.package-output-owner'),'foreign');[IO.File]::WriteAllText((Join-Path $p 'keep.txt'),'keep');Refused {Remove-GeneratedChildren $p @('keep.txt') '.package-output-owner' 'MessageAssistant package build'}}
Check 'database preserved atomically' {$p=CaseFolder 'database';[IO.File]::WriteAllText((Join-Path $p 'temporary.txt'),'temporary');[IO.File]::WriteAllText((Join-Path $p 'messages.db'),'synthetic DB');Refused {Remove-GeneratedChildren $p @('temporary.txt','messages.db') '.package-output-owner' 'MessageAssistant package build'};if(-not(Test-Path (Join-Path $p 'temporary.txt'))){throw 'Cleanup was partially applied.'}}
Check 'backup preserved' {$p=CaseFolder 'backup';[IO.File]::WriteAllText((Join-Path $p 'messages.bak'),'synthetic backup');Refused {Remove-GeneratedChildren $p @('messages.bak') '.package-output-owner' 'MessageAssistant package build'}}
Check 'child traversal refused' {$p=CaseFolder 'traversal';Refused {Remove-GeneratedChildren $p @('../unmarked') '.package-output-owner' 'MessageAssistant package build'}}
Check 'package hash failure preserves intermediate' {$p=CaseFolder 'hash';PackageFixture $p;[IO.File]::WriteAllText((Join-Path $p 'final.exe'),'changed');Refused {Complete-PackageStorage Installer $p};if(-not(Test-Path (Join-Path $p 'payload.zip'))){throw 'Failure lost diagnostics.'}}
Check 'opt in keeps intermediate' {$p=CaseFolder 'keep';PackageFixture $p;$report=Complete-PackageStorage Installer $p -KeepIntermediates;if(-not $report.IntermediatesKept -or -not(Test-Path (Join-Path $p 'payload.zip'))){throw 'Keep switch ignored.'}}
Check 'success removes staging and preserves package' {$p=CaseFolder 'success';PackageFixture $p;$hash=(Get-FileHash (Join-Path $p 'final.exe')).Hash;$report=Complete-PackageStorage Installer $p;if((Test-Path (Join-Path $p 'payload.zip'))-or $report.Payload -or $report.IntermediatesKept -or $hash-ne (Get-FileHash (Join-Path $p 'final.exe')).Hash){throw 'Package completion mismatch.'}}
Check 'project cache traversal refused' {Refused {Clear-ProjectBuildCaches @('src/../../outside')}}
# Remove only this test's exact synthetic files; never recursively delete an unknown tree.
if((Assert-BuildStoragePath $fixture)-ne $fixture -or [IO.File]::ReadAllText($marker)-ne 'synthetic storage policy fixture'){throw 'Fixture ownership changed.'}
$expected=@('.storage-test-owner','unmarked/keep.txt','foreign/.package-output-owner','foreign/keep.txt','database/.package-output-owner','database/temporary.txt','database/messages.db','backup/.package-output-owner','backup/messages.bak','traversal/.package-output-owner','hash/.package-output-owner','hash/final.exe','hash/payload.zip','hash/build-report.json','keep/.package-output-owner','keep/final.exe','keep/payload.zip','keep/build-report.json','success/.package-output-owner','success/final.exe','success/build-report.json')
$items=@(Get-ChildItem -LiteralPath $fixture -Recurse -Force)
foreach($item in $items){if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected link; fixture retained.'};if(-not $item.PSIsContainer -and [IO.Path]::GetRelativePath($fixture,$item.FullName).Replace('\','/') -notin $expected){throw 'Unexpected fixture file; retained.'}}
foreach($item in $items|Where-Object {-not $_.PSIsContainer}){Remove-Item -LiteralPath $item.FullName -Force}
foreach($item in $items|Where-Object {$_.PSIsContainer}|Sort-Object {$_.FullName.Length} -Descending){[IO.Directory]::Delete($item.FullName)}
[IO.Directory]::Delete($fixture)
[void](New-Item -ItemType Directory -Path (Join-Path $BuildStorageRoot 'artifacts/logs') -Force)
[pscustomobject]@{Success=$true;Checks=$results.Count;Cases=$results;FixtureRemoved=$true;RealDataTouched=$false}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $BuildStorageRoot 'artifacts/logs/storage-policy-current.json') -Encoding utf8
Write-Output ($results.Count.ToString()+' storage lifecycle checks passed; synthetic fixture removed.')
