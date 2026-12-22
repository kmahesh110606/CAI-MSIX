param([string]$CertificateThumbprint, [string]$OutputDirectory = "$PSScriptRoot\bin")
$ErrorActionPreference = 'Stop'
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$stage = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ("cai-key-"+[guid]::NewGuid()))).FullName
$assets = [IO.Directory]::CreateDirectory((Join-Path $stage Assets)).FullName
$public = [IO.Directory]::CreateDirectory((Join-Path $stage Public)).FullName
[IO.File]::WriteAllText((Join-Path $public 'provider.txt'),'CAI Key')
$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Directory |
    Where-Object { Test-Path (Join-Path $_.FullName 'x64\makeappx.exe') } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$sdk) { throw 'Install the Windows 10 or 11 SDK to build the key provider.' }
Copy-Item -LiteralPath "$PSScriptRoot\AppxManifest.xml" -Destination $stage
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe "/out:$stage\KeyLauncher.exe" "/win32icon:$PSScriptRoot\..\Desktop\CAI.ico" /reference:System.Windows.Forms.dll "$PSScriptRoot\KeyLauncher.cs"
if ($LASTEXITCODE) { throw 'Key launcher build failed.' }
Add-Type -AssemblyName System.Drawing
$source = [Drawing.Image]::FromFile((Resolve-Path "$PSScriptRoot\..\Desktop\Assets\brand.png"))
try {
    foreach ($entry in @(@('tile',150),@('logo',50),@('small',44))) {
        $size=$entry[1]
        $bitmap=New-Object Drawing.Bitmap($size,$size)
        $graphics=[Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.InterpolationMode='HighQualityBicubic'
            $height=[int]($size*$source.Height/$source.Width)
            $graphics.DrawImage($source,0,[int](($size-$height)/2),$size,$height)
            $bitmap.Save((Join-Path $assets ($entry[0]+'.png')),[Drawing.Imaging.ImageFormat]::Png)
        } finally { $graphics.Dispose(); $bitmap.Dispose() }
    }
} finally { $source.Dispose() }
$path=Join-Path $out 'CAI-Key.msix'
& "$($sdk.FullName)\x64\makeappx.exe" pack /o /d $stage /p $path
if ($LASTEXITCODE) { throw 'MSIX packaging failed.' }
if ($CertificateThumbprint) {
    & "$($sdk.FullName)\x64\signtool.exe" sign /sha1 $CertificateThumbprint /s My /fd SHA256 $path
    if ($LASTEXITCODE) { throw 'MSIX signing failed. The certificate subject must match the manifest publisher.' }
}
