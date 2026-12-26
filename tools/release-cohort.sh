#!/usr/bin/env bash
# Regenerate the derived inventories of the cards changed against origin/main.
set -euo pipefail
dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
export MAJIK_BASH
MAJIK_BASH=$(cygpath -w "$BASH" 2>/dev/null || printf '%s' "$BASH")

for python in python python3; do
    if "$python" -E -c 'import sys; sys.exit(sys.version_info < (3, 7))' >/dev/null 2>&1; then
        exec "$python" -E "$dir/../scripts/release-cohort.py" "$@"
    fi
done
echo 'release-cohort: Python 3.7 or newer is required on PATH' >&2
exit 127
