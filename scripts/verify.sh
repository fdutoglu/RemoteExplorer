#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
for executable in dotnet go ssh; do
  if ! command -v "$executable" >/dev/null; then
    printf 'BLOCKED: required local tool %s is missing.\n' "$executable" >&2
    exit 1
  fi
done
if [[ $(uname -s) == Darwin ]]; then export REMOTE_EXPLORER_VLC_ROOT="$(bash scripts/prepare-vlc-macos.sh "$(bash scripts/host-rid.sh)")"; fi
dotnet --version
go version
ssh -V
(cd helper && go test -mod=mod ./...)
dotnet restore RemoteExplorer.csproj
dotnet build RemoteExplorer.csproj -c Release --no-restore
dotnet run --project tests/CoreTests.csproj -c Release
dotnet run --project tests/MediaTests/MediaTests.csproj -c Release
printf '\nAutomated checks passed. Review docs/RELEASE-CHECKLIST.md for manual UI/security checks.\n'
