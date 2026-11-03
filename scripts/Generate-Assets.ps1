$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assetsPath = Join-Path $PSScriptRoot '..\src\MessageAssistant.Setup\Assets'
New-Item -ItemType Directory -Path $assetsPath -Force | Out-Null
foreach ($asset in @(@('StoreLogo.png',50), @('Square44x44Logo.png',44), @('Square150x150Logo.png',150))) {
    $size = [int]$asset[1]
    $bitmap = New-Object System.Drawing.Bitmap($size, $size)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.Clear([System.Drawing.Color]::FromArgb(31,78,121))
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, [single]($size / 16))
    $graphics.DrawRectangle($pen, [single]($size*.22), [single]($size*.25), [single]($size*.56), [single]($size*.42))
    $graphics.DrawLine($pen, [single]($size*.32), [single]($size*.67), [single]($size*.32), [single]($size*.8))
    $bitmap.Save((Join-Path $assetsPath $asset[0]), [System.Drawing.Imaging.ImageFormat]::Png)
    $pen.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
}
