#!/usr/bin/env bash
# Tests of `tools/catalog.sh --releasable --check`: a copy of the script in a throwaway root, with a stand-in for
# test-slot.sh that writes a canned report where the report test would. No build, no testhost.
#   tools/releasable-check.tests.sh
set -uo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
T=$(mktemp -d "${TMPDIR:-/tmp}/releasable-check-tests.XXXXXX")
trap 'rm -rf "$T"' EXIT
unset CI # catalog.sh then runs dotnet through the stand-in
mkdir -p "$T/tools" "$T/Majik.Core.Api.Tests/Definitions"
cp "$here/catalog.sh" "$T/tools/"
cat >"$T/tools/test-slot.sh" <<'STUB'
#!/usr/bin/env bash
# build: nothing. test: the report is $FAKE_REPORT, or nothing is written (the filter matched no test).
if [[ " $* " == *" dotnet test "* ]]; then
    [[ ! -f $FAKE_REPORT ]] || cp "$FAKE_REPORT" "$MAJIK_CATALOG_RELEASABLE_OUT"
    exit "${FAKE_TEST_EXIT:-0}"
fi
STUB
chmod +x "$T/tools/test-slot.sh" "$T/tools/catalog.sh"
export FAKE_REPORT=$T/report.tsv
held=$T/Majik.Core.Api.Tests/Definitions/releasable-held.tsv

failures=0
check() { # check <what> <command...>
    local what=$1
    shift
    if "$@" >/dev/null 2>&1; then echo "ok   $what"; else echo "FAIL $what"; failures=$((failures + 1)); echo "$OUT"; fi
}
has() { grep -qxF -- "$1" <<<"$OUT"; }
contains() { grep -qF -- "$1" <<<"$OUT"; }
report() { # report <card>:<class>...
    printf 'card\tclass\tunclaimed lines\trefused because\n' >"$FAKE_REPORT"
    local row
    for row in "$@"; do printf '%s\t%s\t\t%s is not implemented.\n' "${row%%:*}" "${row#*:}" "${row%%:*}" >>"$FAKE_REPORT"; done
}
holds() { # holds <line>...
    printf '# card, the reason\n' >"$held"
    (($# == 0)) || printf '%b\n' "$@" >>"$held"
}
run() { OUT=$("$T/tools/catalog.sh" --releasable --check 2>&1); CODE=$?; }

holds
report "Broken Bond:generate"
run
check "a releasable card that is not held fails" test "$CODE" == 1
check "and is named" has "  Broken Bond"

holds 'Broken Bond\twaits for its game'
run
check "a held card passes" test "$CODE" == 0
check "with its reason" has "  Broken Bond: waits for its game"

report "Broken Bond:generate" "Curzon Dax:generate"
run
check "a second card beside a held one fails" test "$CODE" == 1
check "naming that one" has "  Curzon Dax"

report "Broken Bond:generate"
for row in 'Broken Bond' 'Broken Bond\t' 'Broken Bond\t  ' 'Broken Bond\ta\tb'; do
    holds "$row"
    run
    check "a held row without a reason fails ($row)" test "$CODE" == 1
    check "and says so ($row)" contains "a held row is a card, a tab and a reason"
done

holds
report "On the Trail:line not claimed"
run
check "a card with an unclaimed line passes" test "$CODE" == 0
check "and is listed" has "  On the Trail"

holds 'Gone\treleased since'
report "On the Trail:line not claimed"
run
check "nothing to generate passes" test "$CODE" == 0
check "a stale held row is named" has "Held but no longer releasable (delete the row): Gone"

holds 'On the Trail\twaits for its game'
run
check "a held card that is now unclaimed passes" test "$CODE" == 0
check "and its row is not called stale" test -z "$(grep -F 'delete the row' <<<"$OUT")"

for rows in none held; do
    if [[ $rows == held ]]; then holds 'Gone\treleased since'; else holds; fi
    report
    run
    check "a report that names no card fails ($rows held)" test "$CODE" == 1
    check "and says so ($rows held)" contains "the report names no card"
done
: >"$held"
report "On the Trail:line not claimed"
run
check "an empty held file does not hide the report's rows" test "$CODE" == 0

holds
: >"$FAKE_REPORT"
run
check "an empty report fails" test "$CODE" == 1
rm "$FAKE_REPORT"
run
check "a report that was never written fails" test "$CODE" == 1
echo "Unhandled exception" >"$FAKE_REPORT"
run
check "a report without its header fails" test "$CODE" == 1
report "Broken Bond:other"
run
check "a class nobody knows fails" test "$CODE" == 1
report "On the Trail:line not claimed"
FAKE_TEST_EXIT=1 run
check "a failed report test fails" test "$CODE" != 0
rm "$held"
run
check "a missing held list fails" test "$CODE" == 1

OUT=$("$T/tools/catalog.sh" --check 2>&1); CODE=$?
check "--check alone is a usage error" test "$CODE" == 2
OUT=$("$T/tools/catalog.sh" --releasable 2>&1); CODE=$?
check "--releasable alone still prints the report" test "$CODE" == 0 -a -n "$(grep -F 'unclaimed lines' <<<"$OUT")"

((failures == 0)) || { echo "$failures failed"; exit 1; }
