$ErrorActionPreference = 'Stop'
$researchRoot = Split-Path -Parent $PSScriptRoot
$compilerDirectory = 'C:\Program Files\Microsoft Visual Studio\2022\Enterprise\VC\Tools\MSVC\14.44.35207\bin\Hostx64\x64'
$compiler = Join-Path $compilerDirectory 'cl.exe'
$linker = Join-Path $compilerDirectory 'link.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'MSVC x64 compiler is required. This script does not install it.' }
if (-not (Test-Path -LiteralPath $linker)) { throw 'MSVC x64 linker is required.' }
$outputDirectory = Join-Path $researchRoot 'artifacts\HookResearchLab'
[void](New-Item -ItemType Directory -Path $outputDirectory -Force)
$source = Join-Path $researchRoot 'src\HookResearchProbe\NativeCallbackLab.cpp'
$objectFile = Join-Path $outputDirectory 'NativeCallbackLab.obj'
$dllFile = Join-Path $outputDirectory 'NativeCallbackLab.dll'
& $compiler /nologo /c /O2 /GS- /Zl (('/Fo{0}' -f $objectFile)) $source
if ($LASTEXITCODE -ne 0) { throw 'Synthetic native callback DLL compilation failed.' }
& $linker /nologo /DLL /NOENTRY /NODEFAULTLIB /MACHINE:X64 (('/OUT:{0}' -f $dllFile)) $objectFile
if ($LASTEXITCODE -ne 0) { throw 'Synthetic native callback DLL linking failed.' }
& dotnet run --project (Join-Path $researchRoot 'tests\HookResearchProbe.Tests\HookResearchProbe.Tests.csproj') -c Release -- $dllFile
if ($LASTEXITCODE -ne 0) { throw 'Research tests failed.' }
