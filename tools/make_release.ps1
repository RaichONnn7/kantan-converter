# Builds both release files into artifacts\:
#   KantanConverter-Setup-<version>.exe   installer, .NET not included (it adds the .NET 10 Desktop Runtime only when missing)
#   KantanConverter_<version>_win-x64.zip  .NET included; unzip and run
# Needs: .NET 10 SDK, Inno Setup 6 (ISCC.exe), and the LGPL ffmpeg build in tools\ffmpeg (see tools\ffmpeg-build).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

if (-not (Test-Path tools\ffmpeg\ffmpeg.exe)) { throw "tools\ffmpeg\ffmpeg.exe がありません（GitHub Actions の ffmpeg ワークフローの成果物を置いてください）" }
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 (ISCC.exe) が見つかりません" }

foreach ($dir in 'artifacts\publish\win-x64', 'artifacts\publish\win-x64-fd', 'artifacts\release') {
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
}
dotnet publish src\KantanConverter.App -p:PublishProfile=win-x64-fd
if ($LASTEXITCODE) { throw "publish (installer) failed" }
dotnet publish src\KantanConverter.App -p:PublishProfile=win-x64
if ($LASTEXITCODE) { throw "publish (zip) failed" }

$version = (Get-Item artifacts\publish\win-x64\KantanConverter.exe).VersionInfo.FileVersion

& $iscc /Q installer\KantanConverter.iss
if ($LASTEXITCODE) { throw "iscc failed" }
$setup = "artifacts\installer\KantanConverter-Setup-$version.exe"

$stage = 'artifacts\release\KantanConverter'
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item artifacts\publish\win-x64\* $stage -Recurse
$zip = "artifacts\KantanConverter_${version}_win-x64.zip"
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal -Force

foreach ($file in $setup, $zip) {
    "{0}  {1:N1} MB  sha256 {2}" -f (Split-Path $file -Leaf), ((Get-Item $file).Length / 1MB), (Get-FileHash $file).Hash
}
