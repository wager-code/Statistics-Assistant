param([Parameter(Mandatory)][string]$SourceBuild,[string]$OutputDirectory,[switch]$KeepBuildCache)
# Compatibility entry point: reuse the current publisher; never create a GUID copy.
& (Join-Path $PSScriptRoot 'Publish-Managed.ps1') -SourceBuild $SourceBuild -OutputDirectory $OutputDirectory -KeepBuildCache:$KeepBuildCache
