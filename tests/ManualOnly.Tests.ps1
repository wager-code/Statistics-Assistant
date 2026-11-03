$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$ui=Join-Path $root 'src/MessageAssistant'
$project=Get-Content -LiteralPath (Join-Path $ui 'MessageAssistant.csproj') -Raw
if($project -match 'Receiving|Native.*Artifacts|third_party'){throw 'Manual client still packages WeChat components.'}
$code=Get-ChildItem -LiteralPath $ui -Filter '*.cs' -File|Get-Content -Raw
if(($code -join "`n") -match 'MessageAssistant\.Receiving|WeChatProcessLocator|StartAccountRouting|InitializeGroupReception|--receive-live-dir'){throw 'Live receiver remains reachable from client.'}
$app=Get-Content -LiteralPath (Join-Path $ui 'App.xaml.cs') -Raw
if($app -notmatch '"manual-entry"' -or $app -notmatch 'InitializeManualDashboardAsync'){throw 'Manual entry startup missing.'}
$xaml=Get-Content -LiteralPath (Join-Path $ui 'MainWindow.xaml') -Raw
if($xaml -match 'local:(Receive|Monitor|IdentityValidation|Alerts)Workspace|Tag="(accounts|monitors|receive|alerts)"'){throw 'Automatic reception navigation remains.'}
Write-Output 'Manual-only source boundary checks passed.'
