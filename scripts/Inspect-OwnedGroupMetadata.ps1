$ErrorActionPreference='Stop'
$researchRoot=Split-Path -Parent $PSScriptRoot
$clients=@(Get-Process Weixin -ErrorAction Stop | Where-Object {@($_.Modules | Where-Object ModuleName -EQ 'Weixin.dll').Count -gt 0})
if($clients.Count -ne 1){throw 'One known main client required.'}
$client=$clients[0];$image=$client.Modules | Where-Object ModuleName -EQ 'Weixin.dll'
if($image.FileVersionInfo.FileVersion -ne '4.1.10.27' -or (Get-FileHash -LiteralPath $image.FileName).Hash -ne 'F487E4F56930456A25FB0D7B058C77E2DCD364E268D49BDFFF4DC0E3BE26BA36'){throw 'Client profile mismatch.'}
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class OwnedGroupHeaderReader {
 [DllImport("kernel32.dll",SetLastError=true)] public static extern IntPtr OpenProcess(uint rights,bool inherit,int pid);
 [DllImport("kernel32.dll",SetLastError=true)] public static extern bool ReadProcessMemory(IntPtr process,IntPtr address,byte[] bytes,UIntPtr size,out UIntPtr read);
 [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
}
'@
$handle=[OwnedGroupHeaderReader]::OpenProcess(0x410,$false,$client.Id)
if($handle -eq [IntPtr]::Zero){throw 'Read-only process open failed.'}
$manifest=[IO.File]::ReadAllText((Join-Path $researchRoot 'src\MessageAssistant.Receiving\GroupDiscoveryManifest.g.cs'))
try{
 foreach($name in @('NativeGroupDiscovery.dll','NativeGroupDiscoveryUi.dll')){
  $module=$client.Modules | Where-Object ModuleName -EQ $name;if(-not $module){continue}
  $expectedPath=Join-Path $researchRoot ('artifacts\NativeTargetPreview-v07\'+$name)
  if($module.FileName -ne $expectedPath){throw 'Unexpected owned module path.'}
  $field=if($name -eq 'NativeGroupDiscoveryUi.dll'){'UiDllSha256'}else{'DllSha256'}
  $expected=[regex]::Match($manifest,('\b'+$field+'="([A-F0-9]{64})"')).Groups[1].Value
  if($expected.Length -ne 64 -or (Get-FileHash -LiteralPath $expectedPath).Hash -ne $expected){throw 'Owned module hash mismatch.'}
  $local=[Runtime.InteropServices.NativeLibrary]::Load($expectedPath)
  try{
   $export=[Runtime.InteropServices.NativeLibrary]::GetExport($local,'GroupState')
   $remoteAddress=[IntPtr]::new($module.BaseAddress.ToInt64()+$export.ToInt64()-$local.ToInt64())
   $header=[byte[]]::new(112);$read=[UIntPtr]::Zero
   if(-not [OwnedGroupHeaderReader]::ReadProcessMemory($handle,$remoteAddress,$header,[UIntPtr]112,[ref]$read) -or $read.ToUInt64() -ne 112){throw 'Owned metadata header not readable.'}
   if([BitConverter]::ToUInt32($header,0) -ne 0x47525031 -or [BitConverter]::ToUInt32($header,4) -ne 1 -or [BitConverter]::ToUInt32($header,76) -ne 0 -or [BitConverter]::ToUInt32($header,92) -ne $client.Id){throw 'Metadata ABI/session mismatch.'}
   [pscustomobject]@{At=[DateTimeOffset]::Now;ClientPid=$client.Id;Source=$name;Calls=[BitConverter]::ToUInt64($header,16);Records=[BitConverter]::ToUInt64($header,24);Groups=[BitConverter]::ToUInt64($header,32);Invalid=[BitConverter]::ToUInt64($header,40);Dropped=[BitConverter]::ToUInt64($header,48);Active=[BitConverter]::ToUInt64($header,56);Restored=([BitConverter]::ToUInt32($header,64)-eq 1);ReadOnly=$true;BytesRead=112;MessageBodiesRead=$false} | ConvertTo-Json -Compress
  }finally{[Runtime.InteropServices.NativeLibrary]::Free($local)}
 }
}finally{[void][OwnedGroupHeaderReader]::CloseHandle($handle)}
