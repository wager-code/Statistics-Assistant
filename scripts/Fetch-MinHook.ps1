$ErrorActionPreference = 'Stop'
$researchRoot = Split-Path -Parent $PSScriptRoot
$dependencyRoot = Join-Path $researchRoot 'third_party\minhook'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'minhook-1.3.4-manifest.json') -Raw | ConvertFrom-Json
function Get-GitBlob([string]$Path) {
 $bytes = [IO.File]::ReadAllBytes($Path)
 $hash = [Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA1)
 try { $hash.AppendData([Text.Encoding]::ASCII.GetBytes(('blob ' + $bytes.Length + [char]0))); $hash.AppendData($bytes); return [Convert]::ToHexString($hash.GetHashAndReset()).ToLowerInvariant() }
 finally { $hash.Dispose() }
}
foreach ($file in $manifest) {
 if ($file.Path -notmatch '^(LICENSE\.txt|include/MinHook\.h|src/[a-zA-Z0-9_/.]+)$' -or $file.Path.Contains('..')) { throw 'Invalid dependency path.' }
 $destination = Join-Path $dependencyRoot $file.Path
 [void](New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force)
 if (Test-Path -LiteralPath $destination) {
  if ((Get-GitBlob $destination) -ne $file.GitBlob) { throw ('Existing dependency differs: ' + $file.Path) }
  continue
 }
 $temporary = $destination + '.download'
 Invoke-WebRequest -Uri ('https://raw.githubusercontent.com/TsudaKageyu/minhook/c3fcafdc10146beb5919319d0683e44e3c30d537/' + $file.Path) -OutFile $temporary
 if ((Get-GitBlob $temporary) -ne $file.GitBlob) { throw ('Dependency fingerprint mismatch: ' + $file.Path) }
 Move-Item -LiteralPath $temporary -Destination $destination
}
Write-Output ('Verified ' + $manifest.Count + ' MinHook v1.3.4 source/license files. No native code executed.')
