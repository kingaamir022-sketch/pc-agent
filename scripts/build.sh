#!/usr/bin/env bash
# PC Agent Windows agent build (Linux/macOS/CI): single-file win-x64
# self-contained EXE + portable zip. Version comes from /VERSION only.
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION="$(tr -d '[:space:]' < VERSION)"
echo "PC Agent v$VERSION build shuru..."

export DOTNET_CLI_TELEMETRY_OPTOUT=1
if [ -x "$HOME/.dotnet/dotnet" ]; then export PATH="$HOME/.dotnet:$PATH"; fi

echo "== Tests =="
dotnet run --project tests/PcAgent.Tests -c Release

echo "== Publish single-file win-x64 self-contained =="
rm -rf artifacts/publish
dotnet publish src/PcAgent.App -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableWindowsTargeting=true \
  -o artifacts/publish

mkdir -p artifacts
EXE="artifacts/PcAgent-$VERSION-win-x64.exe"
cp artifacts/publish/PcAgent.exe "$EXE"

echo "== Portable zip =="
ZIP="artifacts/PcAgent-$VERSION-win-x64-portable.zip"
rm -f "$ZIP"
(cd artifacts/publish && zip -qr "../$(basename "$ZIP")" PcAgent.exe)

echo "DONE:"
ls -lh "$EXE" "$ZIP"
