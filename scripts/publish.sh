#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ $# -ne 1 ]]; then echo "Usage: $0 linux-x64|linux-arm64|win-x64|win-arm64|osx-x64|osx-arm64" >&2;exit 2;fi
case "$1" in linux-x64|linux-arm64|win-x64|win-arm64|osx-x64|osx-arm64) ;; *) echo 'Invalid runtime' >&2;exit 2;; esac
rm -rf bin obj "dist/$1"
dotnet publish RemoteExplorer.csproj -c Release -r "$1" --self-contained true -o "dist/$1" -p:DebugType=None


if [[ "$1" == osx-* ]]; then vlc=$(bash scripts/prepare-vlc-macos.sh "$1"); ditto "$vlc" "dist/$1/vlc"; fi
