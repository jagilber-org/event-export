#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
mkdir -p "$tmp/bin"
cat > "$tmp/bin/ggshield" <<'SH'
#!/usr/bin/env bash
printf '%s\n' "$GGSHIELD_TEST_OUTPUT"
exit "$GGSHIELD_TEST_EXIT"
SH
chmod +x "$tmp/bin/ggshield"

check() {
  local name="$1" expected="$2" message="$3"
  shift 3
  local result rc
  rc=0
  result=$("$@" 2>&1) || rc=$?
  if [[ $rc -ne $expected || "$result" != *"$message"* ]]; then
    printf 'FAIL: %s (exit %s, expected %s)\n%s\n' "$name" "$rc" "$expected" "$result" >&2
    exit 1
  fi
  printf 'PASS: %s\n' "$name"
}

export GGSHIELD_MAX_RETRIES=1 GGSHIELD_INITIAL_BACKOFF=0
check disabled 0 'GGSHIELD_DISABLED=1' env GGSHIELD_DISABLED=1 PATH="$tmp" /bin/bash "$root/scripts/ggshield-with-retry.sh" secret scan changes
check missing-cli 127 'ggshield is not installed' env PATH="$tmp" /bin/bash "$root/scripts/ggshield-with-retry.sh" secret scan changes

export GGSHIELD_TEST_EXIT=0 GGSHIELD_TEST_OUTPUT='Scan completed'
check success 0 'Scan completed' env PATH="$tmp/bin:$PATH" bash "$root/scripts/ggshield-with-retry.sh" secret scan changes

export GGSHIELD_TEST_EXIT=1 GGSHIELD_TEST_OUTPUT='1 incident found'
check finding 1 '1 incident found' env PATH="$tmp/bin:$PATH" bash "$root/scripts/ggshield-with-retry.sh" secret scan changes

export GGSHIELD_TEST_OUTPUT='1 incident found in rate-limit.txt'
check finding-with-throttle-text 1 '1 incident found' env PATH="$tmp/bin:$PATH" bash "$root/scripts/ggshield-with-retry.sh" secret scan changes

export GGSHIELD_TEST_EXIT=3 GGSHIELD_TEST_OUTPUT='HTTP 429 Too Many Requests'
check throttled 0 'scan was not performed' env PATH="$tmp/bin:$PATH" bash "$root/scripts/ggshield-with-retry.sh" secret scan changes

export GGSHIELD_TEST_OUTPUT='Error: no more API calls available (quota exceeded)'
check quota 0 'scan was not performed' env PATH="$tmp/bin:$PATH" bash "$root/scripts/ggshield-with-retry.sh" secret scan changes

export GGSHIELD_TEST_OUTPUT='A GitGuardian API key is needed'
check no-auth 0 'scan was not performed' env PATH="$tmp/bin:$PATH" bash "$root/scripts/ggshield-with-retry.sh" secret scan changes

export GGSHIELD_TEST_OUTPUT='HTTP 503 Service Unavailable'
check unavailable 0 'scan was not performed' env PATH="$tmp/bin:$PATH" bash "$root/scripts/ggshield-with-retry.sh" secret scan changes

export GGSHIELD_TEST_OUTPUT='Unexpected scanner error'
check other-error 3 'Unexpected scanner error' env PATH="$tmp/bin:$PATH" bash "$root/scripts/ggshield-with-retry.sh" secret scan changes
