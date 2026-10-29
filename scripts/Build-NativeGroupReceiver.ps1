param([string]$OutputDirectory='artifacts\NativeGroupReceiver',[string]$LibraryName='NativeGroupReceiver')
$ErrorActionPreference='Stop'
$researchRoot=Split-Path -Parent $PSScriptRoot
if($LibraryName -notmatch '^[A-Za-z][A-Za-z0-9]*$'){throw 'LibraryName must be a simple owned module name.'}
$output=[IO.Path]::GetFullPath((Join-Path $researchRoot $OutputDirectory))
if(-not $output.StartsWith(($researchRoot+'\artifacts\'),[StringComparison]::OrdinalIgnoreCase)){throw 'Native outputs must stay under project artifacts.'}
[void](New-Item -ItemType Directory -Path (Join-Path $output 'obj') -Force)
$sdkHeaders=Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\Include' -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
if (-not $sdkHeaders -or -not (Test-Path -LiteralPath (Join-Path $sdkHeaders.FullName 'um\Windows.h'))) { throw 'Windows SDK headers not present; do not claim native build success.' }
$buildFile=Join-Path $output 'build.cmd'
$definition=Join-Path $output 'Receiver.def'
[IO.File]::WriteAllText($definition,([IO.File]::ReadAllText((Join-Path $researchRoot 'src\NativeGroupReceiver\Receiver.def')).Replace('LIBRARY NativeGroupReceiver',('LIBRARY '+$LibraryName))),[Text.UTF8Encoding]::new($false))
$commands=@"
@echo off
call "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\Common7\Tools\VsDevCmd.bat" -no_logo -arch=x64 -host_arch=x64
if errorlevel 1 exit /b 1
cd /d "$output\obj"
ml64 /nologo /c "$researchRoot\src\NativeGroupReceiver\ObserverTrampoline.asm"
if errorlevel 1 exit /b 1
cl /nologo /O2 /MT /EHsc /W4 /std:c++17 /LD /D_CRT_SECURE_NO_WARNINGS /I"$researchRoot\src\NativeGroupReceiver" /I"$researchRoot\third_party\minhook\include" "$researchRoot\src\NativeGroupReceiver\LayoutReader.cpp" "$researchRoot\src\NativeGroupReceiver\ReceiverRuntime.cpp" "$researchRoot\third_party\minhook\src\buffer.c" "$researchRoot\third_party\minhook\src\hook.c" "$researchRoot\third_party\minhook\src\trampoline.c" "$researchRoot\third_party\minhook\src\hde\hde64.c" ObserverTrampoline.obj /Fe:"$output\$LibraryName.dll" /link version.lib /DEF:"$definition"
if errorlevel 1 exit /b 1
cl /nologo /O2 /MT /EHsc /W4 /utf-8 /std:c++17 /I"$researchRoot\src\NativeGroupReceiver" "$researchRoot\tests\NativeReceiverLab\NativeReceiverLab.cpp" /Fe:"$output\NativeReceiverLab.exe"
exit /b %errorlevel%
"@
$commands=$commands.Replace('@echo off',"@echo off`r`nchcp 65001 >nul")
$commands=$commands -replace "`r?`n","`r`n"
[IO.File]::WriteAllText($buildFile,$commands,[Text.UTF8Encoding]::new($false))
& cmd.exe /d /c $buildFile 2>&1 | Tee-Object -FilePath (Join-Path $researchRoot 'artifacts\logs\native-receiver-build.txt')
if ($LASTEXITCODE -ne 0) { throw 'Native receiver build failed.' }
& (Join-Path $output 'NativeReceiverLab.exe') (Join-Path $output ($LibraryName+'.dll')) 2>&1 | Tee-Object -FilePath (Join-Path $researchRoot ('artifacts\logs\'+$LibraryName+'-tests.txt'))
if ($LASTEXITCODE -ne 0) { throw 'Native receiver lab failed.' }
$manifestPath=Join-Path $researchRoot 'src\MessageAssistant.Receiving\NativeLabManifest.g.cs'
if($LibraryName -ne 'NativeGroupReceiver'){Copy-Item -LiteralPath (Join-Path $output ($LibraryName+'.dll')) -Destination (Join-Path $output 'NativeGroupReceiver.dll')}
$dllHash=(Get-FileHash -LiteralPath (Join-Path $output ($LibraryName+'.dll')) -Algorithm SHA256).Hash
$exeHash=(Get-FileHash -LiteralPath (Join-Path $output 'NativeReceiverLab.exe') -Algorithm SHA256).Hash
$manifest="namespace MessageAssistant.Receiving;`npublic static class NativeLabManifest { public const string DllSha256=`"$dllHash`"; public const string ExeSha256=`"$exeHash`"; }`n"
[IO.File]::WriteAllText($manifestPath,$manifest,[Text.UTF8Encoding]::new($false))
Get-FileHash -LiteralPath (Join-Path $output 'NativeGroupReceiver.dll') -Algorithm SHA256 | ConvertTo-Json |
 Set-Content -LiteralPath (Join-Path $researchRoot 'artifacts\logs\native-receiver-fingerprint.json') -Encoding utf8
