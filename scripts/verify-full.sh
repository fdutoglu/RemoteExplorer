#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ $# -lt 1 || $# -gt 2 || -z "$1" || "$1" == -* ]]; then
  echo 'Usage: bash scripts/verify-full.sh user@known-host [second-known-host]' >&2
  exit 2
fi
export REMOTE_EXPLORER_TEST_HOST="$1"
if [[ $# -eq 2 ]]; then export REMOTE_EXPLORER_TEST_HOST_2="$2"; fi
export REMOTE_EXPLORER_TEST_BENCHMARK="${REMOTE_EXPLORER_TEST_BENCHMARK:-1}"
export REMOTE_EXPLORER_TEST_MIB="${REMOTE_EXPLORER_TEST_MIB:-64}"
mkdir -p test-results
log="test-results/verify-$(date +%Y%m%d-%H%M%S).log"
echo "Test report: $log"
set +e
(
  set -e
  bash scripts/verify.sh
) 2>&1 | tee "$log"
result=${PIPESTATUS[0]}
set -e
if [[ "$result" -eq 0 ]]; then echo 'Automated suite passed; see SKIP lines for excluded scenarios.' | tee -a "$log"; else echo "Automated suite FAILED (exit $result)." | tee -a "$log"; fi
exit "$result"
