#!/usr/bin/env bash
# Run on a clean checkout of main. Use the same reports and scans as PR CI.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."
source tools/pr-refresh.sh
load_tables || { echo "$TABLES_PROBLEM" >&2; exit 1; }
[[ -z $(git status --porcelain) ]] || { echo "Start from a clean checkout of main." >&2; exit 1; }

export MAJIK_RATCHET_BASE=HEAD
tools/test-slot.sh -- dotnet build Majik.sln -m:1 --no-incremental -p:BannedApiReport=true -p:EntryBaselineReport=true \
    -p:TreatWarningsAsErrors=false --verbosity quiet -clp:ErrorsOnly
python3 scripts/banned-api-baseline.py --lower
python3 scripts/awaited-entry-sites.py --lower

# Each test project runs once, with its registered writer switches.
runner=()
if command -v cygpath >/dev/null; then runner=(tools/test-slot.sh --full "lower-ratchets.sh table writers" --); fi
for project in $(table_rows | cut -d'|' -f6 | sort -u); do
    switches=() filters=()
    while IFS='|' read -r _ _ _ judge switch owner write _; do
        ratchet_table "$judge" && [[ $project == "$owner" && $switch == MAJIK_* && $write != - ]] || continue
        switches+=("$switch=1")
        filters+=("FullyQualifiedName~${write//,/|FullyQualifiedName~}")
    done < <(table_rows)
    if ((${#filters[@]})); then
        filter=$(IFS='|'; echo "${filters[*]}")
        status=0
        result=$(env "${switches[@]}" "${runner[@]}" dotnet test "$project" --no-build --filter "$filter") || status=$?
        printf '%s\n' "$result"
        ((status == 0)) && grep -qE 'Passed: +[1-9]' <<<"$result" || exit 1
    fi
done

# Every growth row on this checkout has already merged. Ratchet uses only
# newly introduced rows, so deleting inherited rows cannot change an allowance.
awk '/^#/' Majik.TestSupport/ratchet-growth.tsv > Majik.TestSupport/ratchet-growth.tsv.tmp
mv Majik.TestSupport/ratchet-growth.tsv.tmp Majik.TestSupport/ratchet-growth.tsv

# Publish only registered ratchet output. Leave the checkout for inspection if
# an update wrote elsewhere or a test failed.
python3 scripts/merge-rows.py --check-lowering
