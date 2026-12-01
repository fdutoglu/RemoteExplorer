#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ $# -gt 1 ]]; then echo 'Usage: scripts/verify-media.sh [known SSH host]' >&2;exit 2;fi
if [[ $# == 1 ]]; then export REMOTE_EXPLORER_TEST_HOST="$1";fi
rid=$(bash scripts/host-rid.sh)
if [[ "$rid" == osx-* ]]; then export REMOTE_EXPLORER_VLC_ROOT="$(bash scripts/prepare-vlc-macos.sh "$rid")";fi
export REMOTE_EXPLORER_THUMB_PROFILE=1
mkdir -p test-results
log="test-results/media-$(date +%Y%m%d-%H%M%S).log"
( cd helper && go test ./... ) 2>&1 | tee "$log"
( dotnet build RemoteExplorer.csproj -c Release && dotnet run --project tests/MediaTests/MediaTests.csproj -c Release ) 2>&1 | tee -a "$log"
echo "Media report: $log"
