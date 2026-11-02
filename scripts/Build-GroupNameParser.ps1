param([string]$OutputDirectory='artifacts/NativeGroupNameParser')
$ErrorActionPreference='Stop';$nameRoot=Split-Path -Parent $PSScriptRoot
$nameOutput=[IO.Path]::GetFullPath((Join-Path $nameRoot $OutputDirectory))
if(-not $nameOutput.StartsWith(($nameRoot+'\artifacts\'),[StringComparison]::OrdinalIgnoreCase)){throw 'Name parser output must stay under project artifacts.'}
& (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory $nameOutput
New-Item -ItemType Directory -Path (Join-Path $nameOutput 'obj') -Force | Out-Null
$nameDefinition=Join-Path $nameOutput 'Group.def'
[IO.File]::WriteAllText($nameDefinition,([IO.File]::ReadAllText((Join-Path $nameRoot 'src/NativeGroupDiscovery/Group.def')).Replace('LIBRARY NativeGroupDiscovery','LIBRARY NativeGroupNameParser')),[Text.UTF8Encoding]::new($false))
$nameCommands=@"
@echo off
chcp 65001 >nul
call "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\Common7\Tools\VsDevCmd.bat" -no_logo -arch=x64 -host_arch=x64
if errorlevel 1 exit /b 1
cd /d "$nameOutput\obj"
ml64 /nologo /c "$nameRoot\src\NativeGroupDiscovery\GroupTrampoline.asm"
if errorlevel 1 exit /b 1
cl /nologo /O2 /MT /EHsc /W4 /utf-8 /std:c++17 /LD /DGROUP_PARSER_SOURCE /D_CRT_SECURE_NO_WARNINGS /I"$nameRoot\src\NativeGroupDiscovery" /I"$nameRoot\third_party\minhook\include" "$nameRoot\src\NativeGroupDiscovery\GroupRuntime.cpp" "$nameRoot\third_party\minhook\src\buffer.c" "$nameRoot\third_party\minhook\src\hook.c" "$nameRoot\third_party\minhook\src\trampoline.c" "$nameRoot\third_party\minhook\src\hde\hde64.c" GroupTrampoline.obj /Fe:"$nameOutput\NativeGroupNameParser.dll" /link /DEF:"$nameDefinition"
if errorlevel 1 exit /b 1
cl /nologo /O2 /MT /EHsc /W4 /utf-8 /std:c++17 /I"$nameRoot\src\NativeGroupDiscovery" "$nameRoot\tests\GroupNameParserLab\GroupNameParserLab.cpp" /Fe:"$nameOutput\GroupDiscoveryLab.exe"
exit /b %errorlevel%
"@
[IO.File]::WriteAllText((Join-Path $nameOutput 'build.cmd'),($nameCommands -replace "`r?`n","`r`n"),[Text.UTF8Encoding]::new($false))
& cmd.exe /d /c (Join-Path $nameOutput 'build.cmd') 2>&1 | Tee-Object -FilePath (Join-Path $nameRoot 'artifacts/logs/group-name-parser-build.txt')
if($LASTEXITCODE -ne 0){throw 'Contact-cache observer build failed'}
& (Join-Path $nameOutput 'GroupDiscoveryLab.exe') (Join-Path $nameOutput 'NativeGroupNameParser.dll') 2>&1 | Tee-Object -FilePath (Join-Path $nameRoot 'artifacts/logs/group-name-parser-lab.txt')
if($LASTEXITCODE -ne 0){throw 'Contact-cache observer fixture failed'}
$nameHash=(Get-FileHash -LiteralPath (Join-Path $nameOutput 'NativeGroupNameParser.dll')).Hash
[IO.File]::WriteAllText((Join-Path $nameRoot 'src/MessageAssistant.Receiving/GroupNameParserManifest.g.cs'),"namespace MessageAssistant.Receiving;`npublic static class GroupNameParserManifest {public const string DllSha256=`"$nameHash`";}`n",[Text.UTF8Encoding]::new($false))
