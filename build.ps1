# Builds dist\DCT-Launcher.exe. Needs the .NET 10 SDK.
param([string]$Out = (Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference = 'Stop'
dotnet publish (Join-Path $PSScriptRoot 'src\App') -c Release -o $Out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Get-ChildItem $Out -File | Where-Object Name -ne 'DCT-Launcher.exe' | Where-Object Extension -in '.pdb', '.xml' | Remove-Item
Get-FileHash (Join-Path $Out 'DCT-Launcher.exe') | Format-List Path, Hash
