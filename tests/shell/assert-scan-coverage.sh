#!/usr/bin/env bash
# Regression tests for scripts/assert-scan-coverage.sh (#252): zero or unreadable
# coverage must fail with ::error; real coverage must pass.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
guard="$root/scripts/assert-scan-coverage.sh"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

check() {
  local name="$1" expected="$2" message="$3"
  shift 3
  local result rc=0
  result=$("$@" 2>&1) || rc=$?
  if [[ $rc -ne $expected || "$result" != *"$message"* ]]; then
    printf 'FAIL: %s (exit %s, expected %s)\n%s\n' "$name" "$rc" "$expected" "$result" >&2
    exit 1
  fi
  printf 'PASS: %s\n' "$name"
}

# Real gitleaks 8.30.1 log lines (ANSI colour codes included, as a TTY shows them).
printf '\033[90m9:07AM\033[0m \033[32mINF\033[0m \033[1m0 commits scanned.\033[0m\n' > "$tmp/gl-empty.log"
printf '\033[32mINF\033[0m \033[1m228 commits scanned.\033[0m\n' > "$tmp/gl-full.log"
printf 'INF scanned ~0 bytes (0) in 1.72ms\n' > "$tmp/gl-dir-empty.log"
printf 'INF scanned ~928979 bytes (928.98 KB) in 71.8ms\n' > "$tmp/gl-dir-full.log"
printf 'INF no leaks found\n' > "$tmp/gl-nocount.log"
printf '{"results":[],"errors":[],"paths":{"scanned":[]}}' > "$tmp/sg-empty.json"
printf '{"results":[],"errors":[],"paths":{"scanned":["a.yml","b.ps1"]}}' > "$tmp/sg-full.json"
printf '{"results":[]}' > "$tmp/sg-nopaths.json"

check gitleaks-0-commits       1 'scanned 0 commits'         bash "$guard" gitleaks-git "$tmp/gl-empty.log"
check gitleaks-228-commits     0 'scanned 228 commit(s)'     bash "$guard" gitleaks-git "$tmp/gl-full.log"
check gitleaks-no-count        1 'could not read'            bash "$guard" gitleaks-git "$tmp/gl-nocount.log"
check gitleaks-dir-0-bytes     1 'scanned 0 bytes'           bash "$guard" gitleaks-dir "$tmp/gl-dir-empty.log"
check gitleaks-dir-bytes       0 'scanned ~928979 byte(s)'   bash "$guard" gitleaks-dir "$tmp/gl-dir-full.log"
check semgrep-0-files          1 'scanned 0 files'           bash "$guard" semgrep "$tmp/sg-empty.json"
check semgrep-2-files          0 'scanned 2 file(s)'         bash "$guard" semgrep "$tmp/sg-full.json"
check semgrep-no-paths         1 'could not read'            bash "$guard" semgrep "$tmp/sg-nopaths.json"
check missing-output           1 'did not run'               bash "$guard" semgrep "$tmp/does-not-exist.json"
check unknown-kind             1 'unknown kind'              bash "$guard" codeql "$tmp/sg-full.json"
