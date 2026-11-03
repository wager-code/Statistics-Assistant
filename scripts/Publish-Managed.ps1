param([string]$OutputDirectory,[switch]$KeepBuildCache)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Build-Storage.ps1')
$client=Resolve-BuildOutput Client $OutputDirectory
& (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory $client
$projects=@('src/MessageAssistant.Core','src/MessageAssistant.Storage','src/MessageAssistant')
Register-ProjectBuildCaches $projects
Push-Location $BuildStorageRoot
try{
 & dotnet publish src/MessageAssistant -c Release -p:Platform=x64 -p:RestorePackagesPath="$BuildStorageRoot\packages" -o $client
 if($LASTEXITCODE -ne 0){throw 'Manual client publish failed.'}
 # Incremental publish may leave old components; remove only these known files.
 foreach($name in @('MessageAssistant.Receiving.dll','MessageAssistant.Receiving.pdb','NativeGroupReceiver.dll','NativeReceiverLab.exe','NativeTargetPreview.exe','NativeTargetPreview.pdb','NativeGroupNamePipeline.dll','NativeGroupDiscovery.dll','NativeGroupDiscoveryUi.dll','NativeGroupSessionDiscovery.dll','NativeGroupNameParser.dll','group-receiver','identity-validation')){
  $target=[IO.Path]::GetFullPath((Join-Path $client $name))
  if([IO.Path]::GetDirectoryName($target)-ne $client){throw 'Unsafe obsolete component path.'}
  if(Test-Path -LiteralPath $target){
   $items=@(Get-Item -LiteralPath $target)+@(Get-ChildItem -LiteralPath $target -Recurse -Force)
   if(@($items|Where-Object {($_.Attributes -band [IO.FileAttributes]::ReparsePoint)-ne 0 -or $_.Name -match '\.db|\.bak$'}).Count){throw 'Link or user data in obsolete component; not removed.'}
   Remove-Item -LiteralPath $target -Recurse -Force
  }
 }
 if(-not $KeepBuildCache){[void](Clear-ProjectBuildCaches $projects)}
 [pscustomobject]@{Success=$true;Directory=$client;ManualEntryOnly=$true;WeChatComponentsIncluded=$false;UserDataTouched=$false}|ConvertTo-Json
}finally{Pop-Location}
