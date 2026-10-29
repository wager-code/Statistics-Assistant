function Read-SharedProbeReport {
 param([Parameter(Mandatory=$true)][string]$Path)
 $stream = [IO.FileStream]::new([IO.Path]::GetFullPath($Path),[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
 try {
  if ($stream.Length -gt 1048576) { throw 'Structured probe report exceeded its limit.' }
  $reader = [IO.StreamReader]::new($stream,[Text.Encoding]::UTF8,$true,4096,$true)
  try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
 } finally { $stream.Dispose() }
}
