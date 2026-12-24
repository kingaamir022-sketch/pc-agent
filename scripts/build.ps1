# PC Agent Windows agent build (Windows): single-file win-x64
# self-contained EXE + portable zip. Version comes from /VERSION only.
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

$Version = (Get-Content VERSION -Raw).Trim()
Write-Host "PC Agent v$Version build shuru..."
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

Write-Host "== Tests =="
dotnet run --project tests/PcAgent.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests fail ho gaye" }

Write-Host "== Publish single-file win-x64 self-contained =="
if (Test-Path artifacts/publish) { Remove-Item artifacts/publish -Recurse -Force }
dotnet publish src/PcAgent.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o artifacts/publish
if ($LASTEXITCODE -ne 0) { throw "Publish fail ho gaya" }

New-Item -ItemType Directory -Force artifacts | Out-Null
$Exe = "artifacts/PcAgent-$Version-win-x64.exe"
Copy-Item artifacts/publish/PcAgent.exe $Exe -Force

Write-Host "== Portable zip =="
$Zip = "artifacts/PcAgent-$Version-win-x64-portable.zip"
if (Test-Path $Zip) { Remove-Item $Zip -Force }
Compress-Archive -Path artifacts/publish/PcAgent.exe -DestinationPath $Zip

Write-Host "DONE:"
Get-Item $Exe, $Zip | Format-Table Name, Length
