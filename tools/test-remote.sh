#!/usr/bin/env bash
# Runs test selections on GitHub's runners instead of this machine, with the
# argument shape of test-slot.sh (workflow .github/workflows/remote-tests.yml).
#   tools/test-remote.sh -- dotnet test <project> [--no-build] --filter "..." [--configuration Debug]   (default Release, as CI)
#   tools/test-remote.sh -- dotnet test <project> --filter "..." --allocation-stress
#       Build once, then run the filter 20 times with a forced competing collection per measurement.
#   tools/covering-tests.sh | tools/test-remote.sh --lines -      every covering line, in parallel
#   A line that runs no dotnet (tools/card-guards.sh) is named "NOT RUN": run it on this machine.
#   tools/test-remote.sh --shard card-data --shard engine -- dotnet test Majik.Core.Tests
#   -Timeout <n>[s|m|h]  how long to wait for the run, queue included (default 90m)
#   --full "<reason>"    a Core or Api run without --filter
#
# The tree must be committed and clean and the commit must be the head of a
# branch on origin; this script never commits or pushes. The repository is
# public: push only what you would put in a draft pull request.
# It waits, one GitHub call every 60 s, prints the failed tests and a summary
# line per selection, and exits:
#   0    every selection ran at least one test and all passed
#   1    a test or the build failed, no test matched, or a job gave no result
#   2    wrong call, dirty tree or unpushed commit
#   69   GitHub unavailable or refused: run it here with tools/test-slot.sh
#   124  timed out (-Timeout, or the job's 30 minute limit)
#   130  interrupted; the run is cancelled
# Ctrl+C or a TERM cancels the run. A hard kill cannot: cancel it with
# `gh run cancel <id>`; each job also stops at its 30 minute limit.
set -uo pipefail

dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
root=$(cd "$dir/.." && pwd)
workflow=remote-tests.yml
# Seconds between GitHub calls. Only tools/test-remote.tests.sh changes it.
poll=${MAJIK_REMOTE_POLL:-60}

say() { echo "test-remote: $*" >&2; }
refuse() { say "$*"; exit 2; }
unavailable() { say "$*"; say "run it on this machine with tools/test-slot.sh instead"; exit 69; }

python=
for candidate in python python3; do
    if "$candidate" -E -c 'import sys; sys.exit(sys.version_info < (3, 7))' >/dev/null 2>&1; then
        python=$candidate
        break
    fi
done
[[ $python ]] || { say "Python 3.7 or newer is required on PATH"; exit 127; }
# A path the native Python and gh can open.
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s\n' "$1"; fi; }
helper() { "$python" -E "$(native "$root/scripts/remote-tests.py")" "$@"; }

[[ $# -gt 0 ]] || { sed -n '2,/^set /{/^set /d;s/^# \{0,1\}//;p}' "${BASH_SOURCE[0]}"; exit 2; }

tmp=$(mktemp -d "${TMPDIR:-/tmp}/test-remote.XXXXXX") || exit 2
run_id=
dispatched=
finished=
# What was not run is said again after the results, so that a pass is not read as all of it.
cleanup() {
    if [[ $finished && -s $tmp/local ]]; then cat "$tmp/local" >&2; fi
    rm -rf "$tmp"
}
trap cleanup EXIT

# --lines - reads standard input, which the parse below and the payload both need.
cat_stdin=
for argument in "$@"; do
    [[ $argument == -- ]] && break
    if [[ $cat_stdin == next && $argument == - ]]; then cat_stdin=yes; break; fi
    cat_stdin=
    [[ $argument == --lines ]] && cat_stdin=next
done
if [[ $cat_stdin == yes ]]; then cat >"$tmp/stdin"; else : >"$tmp/stdin"; fi

# A wrong call is told before anything is asked of git or GitHub.
if ! helper check "$@" <"$tmp/stdin" 2>"$tmp/local"; then
    cat "$tmp/local" >&2
    exit 2
fi
cat "$tmp/local" >&2

# ---- the commit -------------------------------------------------------------------

# A relative --lines file is relative to where the caller stands.
caller=$PWD
cd "$root" || exit 2
status=$(git status --porcelain --untracked-files=normal) || refuse "git status failed in $root"
[[ -z $status ]] || refuse "the tree has uncommitted or untracked files; commit them first:
$(head -10 <<<"$status")"
sha=$(git rev-parse --verify HEAD) || refuse "no commit here"
heads=$(git ls-remote --heads origin) || unavailable "cannot read the branches of origin"
current=$(git symbolic-ref --quiet --short HEAD || true)
branch=
while IFS=$'\t' read -r head ref; do
    [[ $head == "$sha" ]] || continue
    name=${ref#refs/heads/}
    if [[ -z $branch || $name == "$current" ]]; then branch=$name; fi
done <<<"$heads"
[[ $branch ]] || refuse "commit ${sha:0:10} is not the head of a branch on origin. Push it first (git push); this script never pushes.
The repository is public: push only what you would put in a draft pull request."
base=$(git merge-base HEAD origin/main) || refuse "no merge base with origin/main: run git fetch origin main"

repo=${MAJIK_REMOTE_REPO:-}
if [[ -z $repo ]]; then
    url=$(git remote get-url origin) || refuse "no origin remote"
    url=${url%.git}
    [[ $url =~ github\.com[:/]+([^/]+/[^/]+)$ ]] || refuse "origin is not a GitHub repository: $url"
    repo=${BASH_REMATCH[1]}
fi
command -v gh >/dev/null 2>&1 || unavailable "gh is not on PATH"

# ---- dispatch ---------------------------------------------------------------------

request="$(date -u +%Y%m%d%H%M%S)-$$-$RANDOM$RANDOM"
timeout=$(cd "$caller" && helper payload "$(native "$tmp/payload.json")" "$request" "$sha" "$base" "$@" <"$tmp/stdin") || exit 2
timeout=${timeout%$'\r'}
# The dispatch body: the branch whose copy of the workflow runs, and the inputs.
# Its own branch, not main, so the run can write no cache that main's CI reads.
{ printf '{"ref":"%s","inputs":' "$branch"; cat "$tmp/payload.json"; printf '}'; } >"$tmp/dispatch.json"
[[ $branch != *[\"\\]* ]] || refuse "a branch name with a quote or backslash cannot be dispatched"

# The id of our run, by the id in its name; other runs may have started meanwhile.
find_run() {
    local found
    found=$(gh api "repos/$repo/actions/workflows/$workflow/runs?event=workflow_dispatch&per_page=50" \
        --jq ".workflow_runs[] | select(.display_title == \"remote-tests $request\") | .id" 2>"$tmp/gh.err") || return 1
    run_id=$(head -1 <<<"$found" | tr -d '\r')
}

cancel() {
    [[ $dispatched && ! $finished ]] || return 0
    local attempt
    for attempt in 1 2 3; do
        [[ $run_id ]] || find_run || true
        [[ $run_id ]] && break
        sleep "$((poll > 5 ? 5 : poll))"
    done
    if [[ -z $run_id ]]; then
        say "could not find the run to cancel it: look for 'remote-tests $request' in https://github.com/$repo/actions"
    elif gh api -X POST "repos/$repo/actions/runs/$run_id/cancel" >/dev/null 2>"$tmp/gh.err"; then
        say "cancelled run $run_id"
    else
        say "could not cancel run $run_id: gh run cancel $run_id -R $repo"
    fi
}
interrupted() {
    trap '' INT TERM HUP
    say "interrupted: NOT PASSED"
    cancel
    exit 130
}
trap interrupted INT TERM HUP

# A sleep a signal can end at once.
nap() { sleep "$poll" & wait $!; }

gh api -X POST "repos/$repo/actions/workflows/$workflow/dispatches" --input "$(native "$tmp/dispatch.json")" \
    >/dev/null 2>"$tmp/gh.err" || {
    if grep -qiE 'HTTP 404|HTTP 422' "$tmp/gh.err"; then
        say "does $branch hold .github/workflows/$workflow? A branch from before it needs origin/main merged in."
    fi
    unavailable "GitHub refused the dispatch: $(head -3 "$tmp/gh.err")"
}
dispatched=1
say "dispatched ${sha:0:10} of $branch as 'remote-tests $request'; waiting (up to $((timeout / 60))m$((timeout % 60))s, one call every ${poll}s)"

# ---- wait -------------------------------------------------------------------------

SECONDS=0
errors=0
unseen=0
conclusion=
while :; do
    nap
    if ((SECONDS >= timeout)); then
        say "NOT PASSED: still not finished after ${SECONDS}s"
        cancel
        finished=1
        exit 124
    fi
    if [[ -z $run_id ]]; then
        if find_run; then
            errors=0
            if [[ $run_id ]]; then
                say "run https://github.com/$repo/actions/runs/$run_id"
                continue
            fi
            unseen=$((unseen + 1))
        else
            errors=$((errors + 1))
        fi
        if ((unseen >= 8)); then
            say "NOT PASSED: the run never appeared"
            cancel
            finished=1
            unavailable "nothing is known of 'remote-tests $request'"
        fi
    elif state=$(gh api "repos/$repo/actions/runs/$run_id" --jq '.status + " " + (.conclusion // "-")' 2>"$tmp/gh.err"); then
        errors=0
        state=${state%$'\r'}
        if [[ $state == completed\ * ]]; then
            conclusion=${state#completed }
            break
        fi
    else
        errors=$((errors + 1))
    fi
    if ((errors >= 5)); then
        say "NOT PASSED: GitHub stopped answering: $(head -3 "$tmp/gh.err")"
        cancel
        finished=1
        unavailable "the result of run ${run_id:-?} is unknown"
    fi
done
finished=1

# ---- result -----------------------------------------------------------------------

mkdir -p "$tmp/results"
downloaded=
for attempt in 1 2 3; do
    if gh run download "$run_id" -R "$repo" -D "$(native "$tmp/results")" >/dev/null 2>"$tmp/gh.err"; then
        downloaded=1
        break
    fi
    grep -qi 'no valid artifacts' "$tmp/gh.err" && break
    nap
done
if [[ -z $downloaded && $conclusion == success ]]; then
    unavailable "run $run_id succeeded but its results cannot be downloaded: $(head -3 "$tmp/gh.err")"
fi
helper report "$(native "$tmp/payload.json")" "$(native "$tmp/results")" "$conclusion"
code=$?
if ((code != 0)); then
    say "trx and logs of the failures: gh run download $run_id -R $repo"
fi
say "run $run_id took $((SECONDS / 60))m$((SECONDS % 60))s from dispatch to result (conclusion: $conclusion)"
exit "$code"
