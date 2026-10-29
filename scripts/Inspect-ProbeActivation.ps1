# Read package activation metadata; optional launch never requests notification access.
param([switch]$Launch)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Management.Deployment.PackageManager,Windows.Management.Deployment,ContentType=WindowsRuntime]
$manager = New-Object Windows.Management.Deployment.PackageManager
$package = @($manager.FindPackagesForUser('') | Where-Object { $_.Id.Name -eq 'Personal.NotificationProbe.ReadOnly' })[0]
if (-not $package) { throw 'Probe package not found for current user.' }
$entryType = [Windows.ApplicationModel.Core.AppListEntry,Windows.ApplicationModel,ContentType=WindowsRuntime]
$listType = [Collections.Generic.IReadOnlyList`1].MakeGenericType($entryType)
$asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetGenericArguments().Count -eq 1 -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
$operation = $package.GetAppListEntriesAsync()
$task = $asTask.MakeGenericMethod($listType).Invoke($null,@($operation))
$entries = $task.GetAwaiter().GetResult()
$entries | ForEach-Object { [pscustomobject]@{AppUserModelId=$_.AppUserModelId;DisplayName=$_.DisplayInfo.DisplayName} } | ConvertTo-Json
if ($Launch) {
 $entry = @($entries | Where-Object { $_.AppUserModelId -eq ($package.Id.FamilyName+'!App') })[0]
 if (-not $entry) { throw 'No launchable app-list entry for registered probe.' }
 $launchTask = $asTask.MakeGenericMethod([bool]).Invoke($null,@($entry.LaunchAsync()))
 [pscustomobject]@{Launched=$launchTask.GetAwaiter().GetResult();NotificationAccessRequested=$false} | ConvertTo-Json
}
