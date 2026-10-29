param([switch]$Package)
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    & dotnet restore src\NotificationProbe\NotificationProbe.csproj -p:Platform=x64 --packages .\packages
    if ($LASTEXITCODE -ne 0) { throw 'NuGet restore failed.' }
    $buildArgs = @('build', 'src\NotificationProbe\NotificationProbe.csproj', '-c', 'Release', '-p:Platform=x64', '--no-restore')
    if ($Package) { $buildArgs += @('-p:GenerateAppxPackageOnBuild=true', '-p:AppxPackageSigningEnabled=false', '-p:UapAppxPackageBuildMode=SideloadOnly') }
    & dotnet @buildArgs
    if ($LASTEXITCODE -ne 0) { throw 'Probe build/package failed. See docs/ENVIRONMENT.md for prerequisites.' }
} finally { Pop-Location }
