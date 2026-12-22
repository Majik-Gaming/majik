#!/usr/bin/env bash
# Prints the tests that cover your diff, as `dotnet test` lines for tools/test-slot.sh (#6171).
#   tools/covering-tests.sh [<base>]      <base> defaults to origin/main
#   tools/covering-tests.sh --move-rows [<commit>] [--name <branch>]
#                                         moves rows you added to tools/covering-tests.tsv
#                                         into tools/covering-tests/ (tools/README.md)
#
# It reads the diff of the working tree against the merge base of <base> and HEAD
# (committed, staged, unstaged, deleted, moved and new files) and the rows of
# tools/covering-tests.tsv and tools/covering-tests/, and prints one line per test project. It builds nothing,
# fetches nothing and runs no test: you paste the lines, after a build.
# A clean tree prints nothing. A bad base, a bad table or a wrong call prints on
# standard error and exits non-zero. CI is the full run; a green selection does not
# certify a head. The table and how to change it: tools/README.md.
set -euo pipefail

dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)

python=
for candidate in python python3; do
    if "$candidate" -E -c 'import sys; sys.exit(sys.version_info < (3, 7))' >/dev/null 2>&1; then
        python=$candidate
        break
    fi
done
if [[ -z $python ]]; then
    echo "covering-tests: Python 3.7 or newer is required on PATH" >&2
    exit 127
fi

exec "$python" -E "$dir/../scripts/covering-tests.py" "$@"
