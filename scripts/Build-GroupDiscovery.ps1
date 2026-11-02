param([switch]$EnumerationSource,[switch]$UiSource,[switch]$SessionSource,[switch]$PipelineSource,[string]$OutputDirectory='')
$ErrorActionPreference='Stop'
$researchRoot=Split-Path -Parent $PSScriptRoot
if(@($EnumerationSource,$UiSource,$SessionSource,$PipelineSource | Where-Object {$_}).Count -gt 1){throw 'Choose one metadata source.'}
if($EnumerationSource){$PipelineSource=$true}
$probeName=if($EnumerationSource){'NativeGroupEnumeration'}elseif($PipelineSource){'NativeGroupNamePipeline'}elseif($SessionSource){'NativeGroupSessionDiscovery'}elseif($UiSource){'NativeGroupDiscoveryUi'}else{'NativeGroupDiscovery'}
$define=if($PipelineSource){'/DGROUP_PIPELINE_SOURCE'}elseif($SessionSource){'/DGROUP_SESSION_SOURCE'}elseif($UiSource){'/DGROUP_UI_SOURCE'}else{''}
$labSource=if($SessionSource){'tests\GroupSessionLab\GroupSessionLab.cpp'}else{'tests\GroupDiscoveryLab\GroupDiscoveryLab.cpp'}
$runtimeSource=if($PipelineSource){'src\NativeGroupDiscovery\GroupNameQuery.cpp'}else{'src\NativeGroupDiscovery\GroupRuntime.cpp'}
$trampolineObject=if($PipelineSource){''}else{'GroupTrampoline.obj'}
$output=if($OutputDirectory){[IO.Path]::GetFullPath((Join-Path $researchRoot $OutputDirectory))}else{Join-Path $researchRoot ('artifacts\'+$probeName)}
if(-not $output.StartsWith(($researchRoot+'\artifacts\'),[StringComparison]::OrdinalIgnoreCase)){throw 'Group build output must stay under project artifacts.'}
& (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory $output
New-Item -ItemType Directory -Path (Join-Path $output 'obj') -Force | Out-Null
$definition=Join-Path $output 'Group.def'
[IO.File]::WriteAllText($definition,([IO.File]::ReadAllText((Join-Path $researchRoot 'src\NativeGroupDiscovery\Group.def')).Replace('LIBRARY NativeGroupDiscovery',('LIBRARY '+$probeName))),[Text.UTF8Encoding]::new($false))
$commands=@"
@echo off
chcp 65001 >nul
call "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\Common7\Tools\VsDevCmd.bat" -no_logo -arch=x64 -host_arch=x64
if errorlevel 1 exit /b 1
cd /d "$output\obj"
ml64 /nologo /c "$researchRoot\src\NativeGroupDiscovery\GroupTrampoline.asm"
if errorlevel 1 exit /b 1
cl /nologo /O2 /MT /EHsc /W4 /utf-8 /std:c++17 /LD $define /D_CRT_SECURE_NO_WARNINGS /I"$researchRoot\src\NativeGroupDiscovery" /I"$researchRoot\third_party\minhook\include" "$researchRoot\$runtimeSource" "$researchRoot\third_party\minhook\src\buffer.c" "$researchRoot\third_party\minhook\src\hook.c" "$researchRoot\third_party\minhook\src\trampoline.c" "$researchRoot\third_party\minhook\src\hde\hde64.c" $trampolineObject /Fe:"$output\$probeName.dll" /link /DEF:"$definition"
if errorlevel 1 exit /b 1
cl /nologo /O2 /MT /EHsc /W4 /utf-8 /std:c++17 $define /I"$researchRoot\src\NativeGroupDiscovery" "$researchRoot\$labSource" /Fe:"$output\GroupDiscoveryLab.exe"
exit /b %errorlevel%
"@
[IO.File]::WriteAllText((Join-Path $output 'build.cmd'),($commands -replace "`r?`n","`r`n"),[Text.UTF8Encoding]::new($false))
& cmd.exe /d /c (Join-Path $output 'build.cmd') 2>&1 | Tee-Object -FilePath (Join-Path $researchRoot 'artifacts\logs\group-discovery-build.txt')
if($LASTEXITCODE -ne 0){throw 'Group discovery native build failed.'}
$labArguments=@((Join-Path $output ($probeName+'.dll')))
if($PipelineSource){$fixtureSqlite=Get-ChildItem -LiteralPath (Join-Path $researchRoot 'packages/sqlitepclraw.lib.e_sqlite3') -Recurse -File -Filter e_sqlite3.dll | Where-Object {$_.FullName -match '[\\/]win-x64[\\/]native[\\/]'} | Select-Object -First 1;if(-not $fixtureSqlite){throw 'Synthetic SQLite library is missing; no query test claimed.'};$labArguments+=$fixtureSqlite.FullName}
& (Join-Path $output 'GroupDiscoveryLab.exe') @labArguments 2>&1 | Tee-Object -FilePath (Join-Path $researchRoot ('artifacts\logs\'+$probeName+'-tests.txt'))
if($LASTEXITCODE -ne 0){throw 'Group discovery lab failed.'}
$hash=(Get-FileHash (Join-Path $output ($probeName+'.dll')) -Algorithm SHA256).Hash
if($PipelineSource){$manifestName=if($EnumerationSource){'GroupEnumerationManifest'}else{'GroupPipelineManifest'};[IO.File]::WriteAllText((Join-Path $researchRoot ('src/MessageAssistant.Receiving/'+$manifestName+'.g.cs')),"namespace MessageAssistant.Receiving;public static class $manifestName {public const string DllSha256=`"$hash`";}`n",[Text.UTF8Encoding]::new($false));return}
$manifestPath=Join-Path $researchRoot 'src\MessageAssistant.Receiving\GroupDiscoveryManifest.g.cs'
$old=[IO.File]::ReadAllText($manifestPath)
$normal=if($UiSource -or $SessionSource){[regex]::Match($old,'\bDllSha256="([A-F0-9]{64})"').Groups[1].Value}else{$hash}
$ui=if($UiSource){$hash}else{[regex]::Match($old,'\bUiDllSha256="([A-F0-9]{64})"').Groups[1].Value}
$session=if($SessionSource){$hash}else{[regex]::Match($old,'\bSessionDllSha256="([A-F0-9]{64})"').Groups[1].Value}
[IO.File]::WriteAllText($manifestPath,"namespace MessageAssistant.Receiving;`npublic static class GroupDiscoveryManifest {public const string DllSha256=`"$normal`";public const string UiDllSha256=`"$ui`";public const string SessionDllSha256=`"$session`";}`n",[Text.UTF8Encoding]::new($false))
