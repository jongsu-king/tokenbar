#!/bin/bash
# Counts the made-up logs in tests/home and compares with tests/expected.txt.
# Usage: tests/check.sh <path to TokenBar>
set -euo pipefail
app="$1"
here="$(cd "$(dirname "$0")" && pwd)"
work="$(mktemp -d)"
for run in first second; do   # the second run must not count anything again
  "$app" --dump "$work/usage.sqlite" --home "$here/home" --now "$(cat "$here/now.txt")" > "$work/$run.txt"
  diff "$here/expected.txt" "$work/$run.txt"
done
echo "ok"
