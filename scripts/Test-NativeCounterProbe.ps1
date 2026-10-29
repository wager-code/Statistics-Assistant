$ErrorActionPreference='Stop'
$researchRoot=Split-Path -Parent $PSScriptRoot
$output=Join-Path $researchRoot 'artifacts\NativeCounterProbe'
& dotnet publish (Join-Path $researchRoot 'src\NativeCounterProbe\NativeCounterProbe.csproj') -c Release (('-p:RestorePackagesPath={0}' -f (Join-Path $researchRoot 'packages'))) -o $output
if($LASTEXITCODE -ne 0) { throw 'Counter probe publish failed.' }
$exe=Join-Path $output 'NativeCounterProbe.exe'
& $exe --self-check | Tee-Object -FilePath (Join-Path $researchRoot 'artifacts\logs\native-counter-self-check.json')
if($LASTEXITCODE -ne 0) { throw 'Counter self-check failed.' }
& $exe --verify-client-signature 'D:\RJ\Weixin\4.1.2.17\Weixin.dll' | Tee-Object -FilePath (Join-Path $researchRoot 'artifacts\logs\native-counter-signature-positive.json')
if($LASTEXITCODE -ne 0) { throw 'Known Tencent signature was not verified.' }
& $exe --verify-client-signature (Join-Path $researchRoot 'artifacts\NativeGroupReceiver\NativeGroupReceiver.dll') | Tee-Object -FilePath (Join-Path $researchRoot 'artifacts\logs\native-counter-signature-negative.json')
if($LASTEXITCODE -ne 3) { throw 'Unsigned fixture must fail signature verification.' }
$oldClient=$null
foreach($client in @(Get-Process Weixin -ErrorAction SilentlyContinue)) {
 if(@($client.Modules | Where-Object {$_.ModuleName -eq 'Weixin.dll' -and $_.FileVersionInfo.FileVersion -eq '4.1.2.17'}).Count -eq 1) {$oldClient=$client;break}
}
if($oldClient) {
 & $exe --pid $oldClient.Id --agree-count-only | Tee-Object -FilePath (Join-Path $researchRoot 'artifacts\logs\native-counter-version-blocked.jsonl')
 if($LASTEXITCODE -ne 3) { throw 'Wrong running WeChat version must be blocked before injection.' }
} else { Write-Output 'No 4.1.2.17 runtime available: negative version check not executed.' }
Write-Output 'PASS counter platform and signature gates. Current-version negative test never attaches.'
exit 0
