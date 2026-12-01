#!/usr/bin/env bash
# One run for functional integration, real native window, and local app packaging.
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ $# -lt 1 || $# -gt 2 || -z "$1" || "$1" == -* ]]; then
  echo 'Usage: bash scripts/verify-release.sh user@known-host [second-known-host]' >&2; exit 2
fi
export REMOTE_EXPLORER_TEST_MIB="${REMOTE_EXPLORER_TEST_MIB:-256}"
mkdir -p test-results
log="test-results/release-$(date +%Y%m%d-%H%M%S).log"
echo "Release report: $log"
# Smoke has a watchdog to bound native backend or layout startup failures.
smoke(){
  "$@" & local pid=$!
  ( sleep 120; if kill -0 "$pid" 2>/dev/null; then echo 'FAIL: native UI smoke exceeded 120 seconds' >&2; kill -TERM "$pid" 2>/dev/null || true; sleep 2; kill -KILL "$pid" 2>/dev/null || true; fi ) & local watchdog=$!
  local result=0
  wait "$pid" || result=$?
  kill "$watchdog" 2>/dev/null || true
  wait "$watchdog" 2>/dev/null || true
  return "$result"
}
set +e
(
  set -e
  bash scripts/verify-full.sh "$@"
  rid=$(bash scripts/host-rid.sh)
  if [[ "$rid" == osx-* ]]; then
    bash scripts/publish-macos.sh
    exe="$PWD/dist/Remote Explorer.app/Contents/MacOS/RemoteExplorer"
    helper="$PWD/dist/Remote Explorer.app/Contents/MacOS/remote-explorer-sftp"
  else
    bash scripts/publish.sh "$rid"
    exe="$PWD/dist/$rid/RemoteExplorer"; helper="$PWD/dist/$rid/remote-explorer-sftp"
    if [[ "$rid" == win-* ]]; then exe+=.exe; helper+=.exe; fi
  fi
  [[ -x "$exe" && -x "$helper" ]] || { echo 'FAIL: packaged executable or helper missing'; exit 1; }
  app_dir=$(dirname "$exe")
  [[ ! -e "$app_dir/ffmpeg" && ! -e "$app_dir/ffmpeg.exe" ]] || { echo 'FAIL: unexpected standalone FFmpeg in package'; exit 1; }
  if [[ "$rid" == osx-* ]]; then
    [[ -f "$app_dir/vlc/lib/libvlc.dylib" && -d "$app_dir/vlc/plugins" ]] || { echo 'FAIL: packaged LibVLC missing'; exit 1; }
  elif [[ "$rid" == win-* ]]; then
    [[ -n $(find "$app_dir" -name libvlc.dll -print -quit) ]] || { echo 'FAIL: packaged LibVLC missing'; exit 1; }
  else
    echo 'NOTE: Linux uses installed native LibVLC and plugins on the client.'
  fi
  echo 'PASS: packaged application and helper present, no standalone FFmpeg'
  export REMOTE_EXPLORER_NATIVE_TEST_HOST="$1"
  smoke "$exe" --smoke-test
  echo 'PASS: packaged native UI smoke process exited successfully'
  echo 'NOTE: same-session synchronization supports opt-in remote Bash 5.1+; other shells use session routing.'
  echo 'NOTE: native OS drag/drop, real shell keyboard/OSC 7 behavior and physical displays remain manual checks; no claim of production certification.'
) 2>&1 | tee "$log"
result=${PIPESTATUS[0]}
set -e
if [[ "$result" -eq 0 ]]; then
  # An exit code alone is not sufficient: the native process must report its assertions.
  if ! grep -q '^PASS: native application window, independent panes, bounded real grid and folder navigation' "$log"; then
    echo 'FAIL: native UI smoke assertion missing' | tee -a "$log"; exit 1
  fi
  if ! grep -q '^PASS: native independent navigation stays enabled and supersedes stale requests' "$log" || ! grep -q '^PASS: native serialized file operation leaves navigation enabled' "$log"; then
    echo 'FAIL: native independent navigation assertion missing' | tee -a "$log"; exit 1
  fi
  if ! grep -q '^PASS: native breadcrumb, absolute path editing and collapsed filter' "$log"; then
    echo 'FAIL: native navigation assertion missing' | tee -a "$log"; exit 1
  fi
  if ! grep -q '^PASS: native sidebar and independent workspace drawers' "$log"; then
    echo 'FAIL: native workspace drawer assertion missing' | tee -a "$log"; exit 1
  fi
  if ! grep -q '^PASS: native thumbnail slider updates and persists independent size' "$log"; then
    echo 'FAIL: native thumbnail slider assertion missing' | tee -a "$log"; exit 1
  fi
  if ! grep -q '^PASS: native workspace tab close preserves other tabs and last tab' "$log" || ! grep -q '^PASS: native workspace toolbar action group centered' "$log"; then
    echo 'FAIL: native tab or alignment assertion missing' | tee -a "$log"; exit 1
  fi
  if grep -q '^PASS: packaged native terminal same-session bidirectional directory synchronization' "$log" && ! grep -q '^PASS: native individual terminal tab close preserves selected session' "$log"; then
    echo 'FAIL: native terminal tab close assertion missing' | tee -a "$log"; exit 1
  fi
  if ! grep -q '^PASS: native unchanged refresh preserves realized grid cards' "$log" || ! grep -q '^PASS: native background queue preserves navigation and captured destinations' "$log"; then
    echo 'FAIL: native interaction assertions missing' | tee -a "$log"; exit 1
  fi
  if ! grep -q '^PASS: native back forward and parent navigation preserve scroll state' "$log" || ! grep -q '^PASS: native Quick Look displays and navigates preview files' "$log"; then
    echo 'FAIL: native navigation restore assertion missing' | tee -a "$log"; exit 1
  fi
  if ! grep -Eq '^(PASS: packaged native terminal same-session bidirectional directory synchronization|SKIP: native same-session terminal test \(remote login shell is not Bash 5.1\+\))' "$log"; then
    echo 'FAIL: native terminal assertion or explicit unsupported-shell result missing' | tee -a "$log"; exit 1
  fi
  echo 'PASS: consolidated automated release checks (review explicit SKIP and NOTE lines)' | tee -a "$log"
else echo "FAIL: consolidated release checks exited $result" | tee -a "$log"; fi
exit "$result"
