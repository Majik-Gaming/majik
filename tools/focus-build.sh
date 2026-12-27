#!/usr/bin/env bash
# Build and run selected test classes from an isolated test assembly.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
export MAJIK_FOCUS_BASH=$BASH
if [[ $OSTYPE == msys* || $OSTYPE == cygwin* ]]; then
    MAJIK_FOCUS_BASH=$(cygpath -w "$BASH")
fi
for python in python python3; do
    if "$python" -E -c 'import sys; sys.exit(sys.version_info < (3, 8))' >/dev/null 2>&1; then
        exec "$python" -E tools/focus-build.py "$@"
    fi
done
echo 'focus-build: Python 3.8 or newer is required' >&2
exit 127
