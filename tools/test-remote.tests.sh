#!/usr/bin/env bash
# Tests of tools/test-remote.sh: a throwaway repository with a bare origin, and
# stand-ins for gh and dotnet. No network, nothing written to GitHub.
#   tools/test-remote.tests.sh
set -uo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
repo=$(cd "$here/.." && pwd)
T=$(mktemp -d "${TMPDIR:-/tmp}/test-remote-tests.XXXXXX")
trap 'rm -rf "$T"' EXIT
export TMPDIR=$T/tmp
mkdir -p "$TMPDIR" "$T/bin"
export FAKE_GH=$T/gh

failures=0
check() { # check <what> <command...>
    local what=$1
    shift
    if "$@" >/dev/null 2>&1; then echo "ok   $what"; else echo "FAIL $what"; failures=$((failures + 1)); fi
}
has() { grep -qF -- "$1" <<<"$OUT"; }
lacks() { ! grep -qF -- "$1" <<<"$OUT"; }
called() { grep -qF -- "$1" "$FAKE_GH/calls" 2>/dev/null; }
count_calls() { grep -cF -- "$1" "$FAKE_GH/calls" 2>/dev/null || true; }

PY=$(command -v python || command -v python3)

cat >"$T/bin/gh" <<'GH'
#!/usr/bin/env bash
# $FAKE_GH/runs: other people's runs, "<id> <title>", listed before ours.
# Our run is $FAKE_GH/ours (an id; none until the file exists), titled as the
# dispatch asked. $FAKE_GH/states: one "status conclusion" per read of the run,
# the last one repeated. $FAKE_GH/artifacts/<id>: what `run download` copies.
# $FAKE_GH/fail-<dispatch|list|state> holds the message of a refused call.
echo "$*" >>"$FAKE_GH/calls"
refused() { if [[ -f $FAKE_GH/fail-$1 ]]; then cat "$FAKE_GH/fail-$1" >&2; exit 1; fi; }
case $* in
    "api -X POST "*"/dispatches --input "*)
        refused dispatch
        cp "${@: -1}" "$FAKE_GH/dispatch.json" ;;
    "api -X POST "*/cancel) : ;;
    "api "*"/runs?event=workflow_dispatch"*)
        refused list
        wanted=$(sed -n 's/.*display_title == "\([^"]*\)".*/\1/p' <<<"$*")
        {
            cat "$FAKE_GH/runs" 2>/dev/null
            if [[ -f $FAKE_GH/ours ]]; then
                id=$(sed -n 's/.*"request_id": *"\([^"]*\)".*/\1/p' "$FAKE_GH/dispatch.json")
                echo "$(<"$FAKE_GH/ours") remote-tests $id"
            fi
        } | awk -v wanted="$wanted" '{ id = $1; sub(/^[^ ]+ /, ""); if ($0 == wanted) print id }' ;;
    "api "*/actions/runs/*)
        refused state
        head -1 "$FAKE_GH/states"
        [[ $(wc -l <"$FAKE_GH/states") -le 1 ]] || sed -i 1d "$FAKE_GH/states" ;;
    "run download "*)
        if [[ ! -d $FAKE_GH/artifacts/$3 ]]; then echo "no valid artifacts found to download" >&2; exit 1; fi
        cp -r "$FAKE_GH/artifacts/$3/." "${@: -1}" ;;
    *) echo "unexpected: gh $*" >&2; exit 1 ;;
esac
GH
# The client must never run a test here, whatever GitHub says.
printf '#!/usr/bin/env bash\necho "$*" >>"$FAKE_GH/local-runs"\n' >"$T/bin/dotnet"
chmod +x "$T/bin/gh" "$T/bin/dotnet"
export PATH=$T/bin:$PATH

# ---- the repository ----------------------------------------------------------------

work=$T/work
git init -q --bare "$T/origin.git"
git init -q -b main "$work"
cd "$work" || exit 1
git config user.name t && git config user.email t@example.invalid
git config core.autocrlf false
mkdir -p tools scripts .github/workflows
cp "$repo/tools/test-remote.sh" tools/
cp "$repo/scripts/remote-tests.py" "$repo/scripts/ci-shard.py" "$repo/scripts/ci-shards.json" scripts/
chmod +x tools/test-remote.sh
git add -A && git commit -qm base
git remote add origin "$T/origin.git"
git push -q origin main
git switch -qc feature
echo change >change.txt
git add -A && git commit -qm change
export MAJIK_REMOTE_REPO=o/r MAJIK_REMOTE_POLL=0

# result <run> <index> <code> <failed> <passed> [failed test name]
result() {
    mkdir -p "$FAKE_GH/artifacts/$1/remote-result-$2"
    "$PY" - "$FAKE_GH/artifacts/$1/remote-result-$2/result.json" "${@:2}" <<'PY'
import json, sys
path, index, code, failed, passed = sys.argv[1:6]
name = sys.argv[6:]
json.dump({"index": int(index), "project": "Majik.Core.Tests", "code": int(code),
           "why": "passed" if code == "0" else "NO TEST MATCHED the filter, which is not a pass" if failed == "0" else "failed",
           "passed": int(passed), "failed": int(failed), "skipped": 0,
           "failures": [{"name": n, "message": "the message of " + n} for n in name], "errors": [],
           "build_seconds": 1, "test_seconds": 2}, open(path, "w"))
PY
}
# fresh — nothing answered; our run is 42 and succeeded, another run is 41
fresh() {
    rm -rf "$FAKE_GH"
    mkdir -p "$FAKE_GH"
    echo "41 remote-tests 20260101000000-1-1" >"$FAKE_GH/runs"
    echo 42 >"$FAKE_GH/ours"
    echo "completed success" >"$FAKE_GH/states"
}
run() {
    OUT=$(bash tools/test-remote.sh "$@" 2>&1)
    CODE=$?
    OUT=${OUT//$'\r'/}
}
FILTER=(-- dotnet test Majik.Core.Tests --no-build --filter 'FullyQualifiedName~A.')
no_calls() { [[ ! -s $FAKE_GH/calls ]]; }

# ---- refusals ----------------------------------------------------------------------

fresh
run "${FILTER[@]}"
check "an unpushed commit is refused" test "$CODE" == 2
check "and says to push, which the script never does" has "is not the head of a branch on origin. Push it first"
check "with no call to GitHub" no_calls
check "nothing was pushed" test -z "$(git ls-remote --heads "$T/origin.git" feature)"
git push -q origin feature

echo more >>change.txt
run "${FILTER[@]}"
check "a changed file is refused" test "$CODE" == 2
check "and named" has "change.txt"
git checkout -q change.txt
echo new >new.txt
run "${FILTER[@]}"
check "an untracked file is refused" test "$CODE" == 2
rm new.txt
check "with no call to GitHub" no_calls

fresh
run -- dotnet test Majik.Core.Tests
check "Core without a filter is refused" test "$CODE" == 2
run -- dotnet build Majik.sln
check "another command is refused" test "$CODE" == 2
check "with no call to GitHub" no_calls

# ---- our run, not the newest -------------------------------------------------------

fresh
result 41 0 1 1 0 Somebody.Elses
result 42 0 0 0 7
run "${FILTER[@]}"
check "a passing run exits 0" test "$CODE" == 0
check "and prints the summary line" has "Passed!  - Failed: 0, Passed: 7, Skipped: 0, Total: 7 - Majik.Core.Tests"
check "of our run, not of the run dispatched at the same moment" called "run download 42"
check "which is never read" lacks "Somebody.Elses"
check "dispatched on the pushed branch" grep -qF '"ref":"feature"' "$FAKE_GH/dispatch.json"
check "with the commit" grep -qF "$(git rev-parse HEAD)" "$FAKE_GH/dispatch.json"
check "and where it left main" grep -qF "$(git rev-parse origin/main)" "$FAKE_GH/dispatch.json"
check "one dispatch, one look for the run, one read of it" test "$(count_calls 'api ')" == 3

fresh
rm "$FAKE_GH/ours"
run "${FILTER[@]}"
check "a run that never appears is 69, never another's" test "$CODE" == 69
check "and says to use the local wrapper" has "tools/test-slot.sh"

fresh
printf '%s\n' "queued -" "in_progress -" "completed success" >"$FAKE_GH/states"
result 42 0 0 0 1
run "${FILTER[@]}"
check "a queued run is waited for" test "$CODE" == 0
check "one call for each look at the run" test "$(count_calls 'actions/runs/42 ')" == 3

fresh
result 42 0 0 0 1
mkdir -p elsewhere
echo "tools/test-slot.sh -- dotnet test Majik.Bot.Tests --filter 'B.'" >"$T/lines.txt"
cp "$T/lines.txt" "$TMPDIR/lines.txt"
cd elsewhere || exit 1
OUT=$(cp "$T/lines.txt" lines.txt && git -C .. config core.excludesFile "$T/ignore" && printf 'elsewhere/\n' >"$T/ignore" && bash ../tools/test-remote.sh --lines lines.txt 2>&1)
CODE=$?
cd "$work" || exit 1
check "a relative --lines file is read from where the caller stands" test "$CODE" == 0
rm -rf elsewhere

fresh
result 42 0 0 0 1
run --lines - <<<"tools/card-guards.sh
tools/test-slot.sh -- dotnet test Majik.Bot.Tests --no-build --filter 'B.'"
check "a card-guards line does not stop the other lines" test "$CODE" == 0
check "and is named as not run, before and after the results" \
    test "$(grep -c 'NOT RUN here, run it on this machine: tools/card-guards.sh' <<<"$OUT")" == 2

# ---- failures ----------------------------------------------------------------------

fresh
echo "completed failure" >"$FAKE_GH/states"
result 42 0 1 1 6 'Ns.Class.Fails(x: "a b")'
run "${FILTER[@]}"
check "a failed test exits 1" test "$CODE" == 1
check "with its name" has 'Failed Ns.Class.Fails(x: "a b")'
check "and message" has 'the message of Ns.Class.Fails'
check "and how to read the trx" has "gh run download 42 -R o/r"

fresh
echo "completed failure" >"$FAKE_GH/states"
result 42 0 1 0 0
run "${FILTER[@]}"
check "a selection that matches no test exits 1" test "$CODE" == 1
check "and says so" has "NO TEST MATCHED"

fresh
echo "completed cancelled" >"$FAKE_GH/states"
run "${FILTER[@]}"
check "a cancelled run is not passed" test "$CODE" == 1
check "and says so" has "NOT PASSED - no result for selection 1"

fresh
echo "completed timed_out" >"$FAKE_GH/states"
run "${FILTER[@]}"
check "a run GitHub timed out exits 124" test "$CODE" == 124

fresh
echo "completed cancelled" >"$FAKE_GH/states"
result 42 0 0 0 5
run "${FILTER[@]}"
check "passes in a cancelled run are not a pass" test "$CODE" == 1

fresh
result 42 0 0 0 5
run --lines - <<<"tools/test-slot.sh -- dotnet test Majik.Core.Tests --no-build --filter 'A.'
tools/test-slot.sh -- dotnet test Majik.Bot.Tests --no-build --filter 'B.'"
check "one selection without a result fails a successful run" test "$CODE" == 1
check "naming it" has "no result for selection 2 (Majik.Bot.Tests)"

fresh
echo "in_progress -" >"$FAKE_GH/states"
export MAJIK_REMOTE_POLL=1
run -Timeout 2s "${FILTER[@]}"
check "-Timeout gives up with 124" test "$CODE" == 124
check "and cancels the run" called "api -X POST repos/o/r/actions/runs/42/cancel"
check "and is not a pass" has "NOT PASSED"

fresh
echo "in_progress -" >"$FAKE_GH/states"
bash tools/test-remote.sh "${FILTER[@]}" >"$T/out" 2>&1 &
client=$!
for _ in $(seq 100); do [[ $(count_calls 'actions/runs/42') -ge 1 ]] && break; sleep 0.2; done
kill -TERM "$client"
wait "$client"
CODE=$?
OUT=$(<"$T/out")
check "an interrupted wait exits 130" test "$CODE" == 130
check "and cancels its run" called "api -X POST repos/o/r/actions/runs/42/cancel"
check "and is not a pass" has "NOT PASSED"
export MAJIK_REMOTE_POLL=0

# ---- GitHub unavailable ------------------------------------------------------------

fresh
echo "HTTP 503: unavailable" >"$FAKE_GH/fail-dispatch"
run "${FILTER[@]}"
check "a refused dispatch is 69" test "$CODE" == 69
check "and says to use the local wrapper" has "run it on this machine with tools/test-slot.sh"

fresh
echo "HTTP 403: API rate limit exceeded" >"$FAKE_GH/fail-state"
run "${FILTER[@]}"
check "reads that keep failing are 69" test "$CODE" == 69
check "after five tries, then cancel" test "$(count_calls 'api repos/o/r/actions/runs/42 ')" == 5
check "no test ever ran on this machine" test ! -e "$FAKE_GH/local-runs"

# ---- special characters ------------------------------------------------------------

special="(Category=Guard)&FullyQualifiedName!~A.B|DisplayName~\"it's \\(x\\)\" \$(touch $T/injected) \`touch $T/injected\` ; %z% > <"
fresh
result 42 0 0 0 1
run -- dotnet test Majik.Core.Tests --filter "$special"
check "a filter of special characters is sent" test "$CODE" == 0
check "byte for byte" test "$("$PY" -c 'import base64,gzip,json,sys; d=json.load(open(sys.argv[1])); print(json.loads(gzip.decompress(base64.b64decode(d["inputs"]["selections"])))[0]["filter"],end="")' "$FAKE_GH/dispatch.json")" == "$special"
check "and nothing in it ran" test ! -e "$T/injected"

if ((failures)); then echo "$failures failed"; exit 1; fi
echo "all passed"
