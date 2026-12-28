#!/usr/bin/env bash
# Runs the per-card guards over only the cards your diff changes (majik.project item 354202753).
#   tools/card-guards.sh [--max-cases N] [<base>]      <base> defaults to origin/main
#
# Build first for code changes (the refusal names the builds). A definition-data-only change refreshes stale test outputs.
# The cards are those of the changed records
# (Majik.Core/CardData/Records), definitions (CardData/Defined) and card JSON
# (CardData/Cards); the classes are the family classes with a per-card check, the
# tests that name a changed card and the @cards rows of tools/covering-tests/. It
# runs them with MAJIK_GUARD_CARDS set, one test slot at a time. CI never sets
# that variable and runs every card. See tools/README.md.
set -euo pipefail

dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)

# Python starts the test runs with this same shell: on Windows a bare "bash" may be another one.
MAJIK_BASH=$(cygpath -w "$BASH" 2>/dev/null || printf '%s' "$BASH")
export MAJIK_BASH

exec "$dir/covering-tests.sh" --card-guards "$@"
