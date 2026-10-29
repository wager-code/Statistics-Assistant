# Use Windows PowerShell 5.1. Launch only the registered entry; never silently fall back to a bare EXE.
$ErrorActionPreference = 'Stop'
$package = Get-AppxPackage -Name Personal.NotificationProbe.ReadOnly
if (-not $package) { throw 'NotificationProbe is not registered. Run Register-Probe.ps1 first.' }
if (-not ('ProbeRegisteredLauncher' -as [type])) {
 Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class ProbeRegisteredLauncher {
 [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 private interface IApplicationActivationManager {
  [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId, [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint processId);
 }
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
 private static extern int GetPackageFullName(IntPtr process,ref uint length,StringBuilder name);
 public static uint Launch(string appId) {
  object manager=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("45ba127d-10a8-46ea-8ab7-56ea9078943c")));
  try {
   uint processId;
   int result=((IApplicationActivationManager)manager).ActivateApplication(appId,null,0,out processId);
   Marshal.ThrowExceptionForHR(result); return processId;
  } finally { Marshal.FinalReleaseComObject(manager); }
 }
 public static string PackageName(IntPtr process) {
  uint length=0; int result=GetPackageFullName(process,ref length,null);
  if(result!=122) throw new InvalidOperationException("Package query failed: "+result);
  StringBuilder name=new StringBuilder((int)length);
  result=GetPackageFullName(process,ref length,name);
  if(result!=0) throw new InvalidOperationException("Package query failed: "+result);
  return name.ToString();
 }
}
'@
}
$manifest = Get-AppxPackageManifest -Package $package.PackageFullName
$runtimeBehavior = $manifest.Package.Applications.Application.GetAttribute('RuntimeBehavior','http://schemas.microsoft.com/appx/manifest/uap/windows10/10')
$externalNodes = $manifest.GetElementsByTagName('AllowExternalContent','http://schemas.microsoft.com/appx/manifest/uap/windows10/10')
if ($runtimeBehavior -eq 'win32App' -and $externalNodes.Count -eq 1 -and $externalNodes[0].InnerText -eq 'true') {
 # The embedded msix element and registered ExternalLocation supply identity at CreateProcess.
 $exePath = Join-Path $package.InstallLocation 'NotificationProbe.exe'
 $probeProcess = Start-Process -FilePath $exePath -WindowStyle Normal -PassThru
 $launchedProcessId = $probeProcess.Id
} else {
 $appId = $package.PackageFamilyName + '!App'
 $launchedProcessId = [ProbeRegisteredLauncher]::Launch($appId)
 $probeProcess = Get-Process -Id $launchedProcessId -ErrorAction Stop
}
for ($attempt=0; $attempt -lt 40; $attempt++) {
 $probeProcess.Refresh()
 if ($probeProcess.HasExited) { throw 'Registered probe exited during startup.' }
 if ($probeProcess.MainWindowTitle -like 'NotificationProbe*') { break }
 Start-Sleep -Milliseconds 125
}
$actualIdentity = [ProbeRegisteredLauncher]::PackageName($probeProcess.Handle)
if ($actualIdentity -ne $package.PackageFullName) { throw 'Launched process identity does not match the registered probe package.' }
if (-not $probeProcess.Responding -or $probeProcess.MainWindowTitle -notlike 'NotificationProbe*') { throw 'Registered identity exists, but no responsive probe window was observed.' }
$result = [ordered]@{
 CheckedAtShanghai = [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTimeOffset]::UtcNow,'China Standard Time').ToString('o')
 ProcessId = $launchedProcessId
 Responding = $probeProcess.Responding
 Title = $probeProcess.MainWindowTitle
 PackageFullName = $actualIdentity
 PackageIdentityVerified = $true
 NotificationAccessRequestedByScript = $false
 RealNotificationReadVerified = $false
}
$projectPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$logPath = Join-Path $projectPath 'artifacts\logs\registered-probe-startup.json'
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($logPath)) | Out-Null
$json = $result | ConvertTo-Json
[IO.File]::WriteAllText($logPath,$json,[Text.UTF8Encoding]::new($false))
$json
