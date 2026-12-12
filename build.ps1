# Builds dist\DCT-Launcher.exe. Needs the .NET 10 SDK.
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'dist'
dotnet publish (Join-Path $PSScriptRoot 'src\App') -c Release -o $out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Get-ChildItem $out -File | Where-Object Name -ne 'DCT-Launcher.exe' | Where-Object Extension -in '.pdb', '.xml' | Remove-Item
Get-FileHash (Join-Path $out 'DCT-Launcher.exe') | Format-List Path, Hash
