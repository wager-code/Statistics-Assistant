function Get-ProbeListenerSnapshot {
 param([Parameter(Mandatory=$true)][int]$ProcessId)
 $queryErrors = @()
 $rows = @(Get-NetTCPConnection -OwningProcess $ProcessId -State Listen -ErrorAction SilentlyContinue -ErrorVariable queryErrors | Select-Object LocalAddress,LocalPort)
 $unexpectedErrors = @($queryErrors | Where-Object { $_.FullyQualifiedErrorId -notlike 'CmdletizationQuery_NotFound,*' })
 [pscustomobject]@{QuerySucceeded=($unexpectedErrors.Count -eq 0);Listeners=$rows;
     NoObservedExternalListener=($unexpectedErrors.Count -eq 0 -and @($rows | Where-Object LocalAddress -NotIn @('127.0.0.1','::1')).Count -eq 0);
     ErrorIds=@($unexpectedErrors | ForEach-Object FullyQualifiedErrorId)}
}
