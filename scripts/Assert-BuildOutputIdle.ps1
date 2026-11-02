param([Parameter(Mandatory)][string[]]$Directory,[switch]$AllowProjectCache)
$ErrorActionPreference='Stop'
$guardRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$guardFiles=[Collections.Generic.List[string]]::new()
foreach($guardDirectory in $Directory){
 $guardPath=if([IO.Path]::IsPathRooted($guardDirectory)){[IO.Path]::GetFullPath($guardDirectory)}else{[IO.Path]::GetFullPath((Join-Path $guardRoot $guardDirectory))}
 $guardProjectCache=$AllowProjectCache -and ([IO.Path]::GetRelativePath($guardRoot,$guardPath) -match '^(src|tests)\\[^\\]+\\(bin|obj)$')
 if(-not $guardPath.StartsWith($guardRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)-and -not $guardProjectCache){throw 'Only project artifacts or explicitly allowed project caches may be checked.'}
 for($part=$guardPath;$part -and $part.StartsWith($guardRoot,[StringComparison]::OrdinalIgnoreCase);$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part)-and ((Get-Item -LiteralPath $part).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Reparse point in build output ancestry.'}}
 if(-not(Test-Path -LiteralPath $guardPath)){continue}
 $guardItems=@(Get-Item -LiteralPath $guardPath)+@(Get-ChildItem -LiteralPath $guardPath -Recurse -Force)
 if(@($guardItems|Where-Object {($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0}).Count){throw 'Reparse points are not allowed in reusable build output.'}
 foreach($guardFile in $guardItems|Where-Object {-not $_.PSIsContainer -and $_.Extension -in @('.exe','.dll','.pdb','.pri','.xbf','.db','.db-wal','.db-shm')}){$guardFiles.Add($guardFile.FullName)}
}
if($guardFiles.Count -eq 0){return}
if(-not ('OwnedBuildResourceGuard' -as [type])){Add-Type -TypeDefinition @'
using System;using System.Text;using System.Runtime.InteropServices;
public static class OwnedBuildResourceGuard {
 [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)]static extern int RmStartSession(out uint handle,uint flags,StringBuilder key);
 [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)]static extern int RmRegisterResources(uint handle,uint count,string[] files,uint apps,IntPtr processes,uint services,string[] names);
 [DllImport("rstrtmgr.dll")]static extern int RmGetList(uint handle,out uint needed,ref uint count,IntPtr infos,ref uint reasons);
 [DllImport("rstrtmgr.dll")]static extern int RmEndSession(uint handle);
 public static void Check(string[] files){uint handle;int result=RmStartSession(out handle,0,new StringBuilder(33));if(result!=0)throw new Exception("Resource guard unavailable: "+result);try{result=RmRegisterResources(handle,(uint)files.Length,files,0,IntPtr.Zero,0,null);if(result!=0)throw new Exception("Resource registration failed: "+result);uint needed,count=0,reasons=0;result=RmGetList(handle,out needed,ref count,IntPtr.Zero,ref reasons);if(result!=0||needed!=0||count!=0)throw new Exception("Build output is occupied or cannot be verified; no overwrite. Code "+result+", owners "+needed);}finally{RmEndSession(handle);}}
}
'@}
[OwnedBuildResourceGuard]::Check($guardFiles.ToArray())
Write-Output ('Windows Restart Manager verified '+$guardFiles.Count+' files: no applications or services using build output.')
