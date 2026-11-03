$ErrorActionPreference = 'Continue'
$os = Get-CimInstance Win32_OperatingSystem
$locator = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$visualStudio = if (Test-Path $locator) { (& $locator -all -products '*' -format json | ConvertFrom-Json) | Select-Object displayName,installationVersion,installationPath }
[ordered]@{
    CheckedAt = (Get-Date).ToString('o')
    Windows = $os | Select-Object Caption,Version,BuildNumber,OSArchitecture
    Dotnet = @(& dotnet --info)
    VisualStudio = @($visualStudio)
    WindowsSdkIncludes = @(Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\Include" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
    Note = 'Read-only build environment inspection.'
} | ConvertTo-Json -Depth 6
