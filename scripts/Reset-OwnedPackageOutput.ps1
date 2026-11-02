param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference='Stop'
$packageRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$packageOutput=if([IO.Path]::IsPathRooted($Directory)){[IO.Path]::GetFullPath($Directory)}else{[IO.Path]::GetFullPath((Join-Path $packageRoot $Directory))}
if(-not $packageOutput.StartsWith($packageRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Package output must stay inside project artifacts.'}
& (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory $packageOutput
if(Test-Path -LiteralPath $packageOutput){
 if(-not (Get-Item -LiteralPath $packageOutput).PSIsContainer){throw 'Package output is not a directory.'}
 $packageMarker=Join-Path $packageOutput '.package-output-owner';$packageReport=Join-Path $packageOutput 'build-report.json'
 $packageOwned=(Test-Path -LiteralPath $packageMarker)-and ([IO.File]::ReadAllText($packageMarker)-eq 'MessageAssistant package build')
 if(-not $packageOwned -and (Test-Path -LiteralPath $packageReport)){
  $packagePrevious=Get-Content -LiteralPath $packageReport -Raw|ConvertFrom-Json
  $packageProduct=if($packagePrevious.Installer){$packagePrevious.Installer}else{$packagePrevious.Package}
  $packageOwned=$packagePrevious.Success -eq $true -and $packagePrevious.Installed -eq $false -and $packageProduct -and ([IO.Path]::GetFullPath($packageProduct).StartsWith($packageOutput+'\',[StringComparison]::OrdinalIgnoreCase))
 }
 if(-not $packageOwned -and @(Get-ChildItem -LiteralPath $packageOutput -Force).Count){throw 'Refusing to reset output without an owned package build marker/report.'}
 $packageItems=@(Get-ChildItem -LiteralPath $packageOutput -Recurse -Force)
 if(@($packageItems|Where-Object {$_.Name -match '\.(db|sqlite|sqlite3)(-wal|-shm|-journal)?$' -or $_.Name -eq 'data'}).Count){throw 'Potential user data in package output; reset refused.'}
 # The resolved absolute target, ownership and reparse/occupancy checks above
 # all refer to this same directory; never pass the target to another shell.
 Remove-Item -LiteralPath $packageOutput -Recurse -Force
}
[void](New-Item -ItemType Directory -Path $packageOutput)
[IO.File]::WriteAllText((Join-Path $packageOutput '.package-output-owner'),'MessageAssistant package build')
Write-Output $packageOutput
