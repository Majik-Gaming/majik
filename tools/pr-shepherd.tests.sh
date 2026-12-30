#!/usr/bin/env bash
# Tests of tools/pr-shepherd.sh (#5369): canned GraphQL answers, and stand-ins for
# gh, pr-refresh.sh and sleep. No network, nothing written to GitHub.
#   tools/pr-shepherd.tests.sh [--watcher-gaps]
set -uo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
repo=$(cd "$here/.." && pwd)
T=$(mktemp -d "${TMPDIR:-/tmp}/pr-shepherd-tests.XXXXXX") || exit 1
declare -A running=()
cleanup_tests() {
    local pid deadline
    trap '' INT TERM
    for pid in "${!running[@]}"; do
        # Git Bash can miss a signal during startup. The leader may
        # also exit before its timer or lock holder.
        deadline=$((SECONDS + 3))
        while kill -0 "$pid" 2>/dev/null || kill -0 -- "-$pid" 2>/dev/null; do
            kill -KILL -- "-$pid" 2>/dev/null
            if ((SECONDS >= deadline)); then
                echo "FAIL timed out cleaning up ${running[$pid]} (group $pid)" >&2
                break
            fi
            sleep 0.1
        done
    done
    rm -rf "$T"
}
trap cleanup_tests EXIT
trap 'exit 130' INT TERM
timed_out() { echo "FAIL timed out waiting for $* (line ${BASH_LINENO[1]})" >&2; exit 1; }
export TMPDIR=$T/tmp
mkdir -p "$TMPDIR" "$T/bin" "$T/gh"

failures=0
check() { # check <what> <command...>
    local what=$1
    shift
    if "$@" >/dev/null 2>&1; then echo "ok   $what"; else echo "FAIL $what"; failures=$((failures + 1)); fi
}
has() { grep -qF -- "$1" <<<"$OUT"; }       # has <text>: the output holds it
lacks() { ! grep -qF -- "$1" <<<"$OUT"; }
called() { grep -qF -- "$1" "$FAKE_GH/calls" 2>/dev/null; }
uncalled() { ! grep -qF -- "$1" "$FAKE_GH/calls" 2>/dev/null; }
count_calls() { grep -cF -- "$1" "$FAKE_GH/calls" 2>/dev/null || true; }
# What READY says of a pull request whose files and builder say nothing.
UNSAID='route reviewer; built by unknown'

# ---- stand-ins ------------------------------------------------------------------

cat >"$T/bin/gh" <<'EOF'
#!/usr/bin/env bash
# The graphql answer is $FAKE_GH/graphql.json, or the n-th of $FAKE_GH/seq/<n> (a
# file starting with "ERROR " fails with the rest as its message). Writes are only
# logged, in $FAKE_GH/calls.
# The query for named pull requests that are not open (--wake-on-merge) is answered
# from $FAKE_GH/lookup.json, or the n-th of $FAKE_GH/lookup-seq/<n>, the same way;
# with $FAKE_GH/lookup-exit it also fails with that status, as gh does when the
# answer holds errors beside its data.
# A listing of main's runs is answered from $FAKE_GH/get/runs-<event>, and a run's log
# archive from $FAKE_GH/get/<run id>-logs.
# A graphql answer file may have a sidecar: <file>.err is printed to stderr and
# <file>.exit is the status, as gh does when a refused response is printed with -i
# (headers, then the body). A write may be refused $FAKE_GH/limit-times times
# (always when that file is absent) with the response in $FAKE_GH/limit-response.
case "$1 $2" in
    "api graphql")
        if [[ $* == *'pullRequest(number: $number)'* ]]; then
            echo "${*//$'\n'/ }" >>"$FAKE_GH/file-queries"
            [[ -f $FAKE_GH/files ]] || exit 1
            cat "$FAKE_GH/files"
            exit
        fi
        if [[ $* == *"pullRequest(number:"* ]]; then
            n=$(($(cat "$FAKE_GH/lookup-count" 2>/dev/null || echo 0) + 1))
            echo "$n" >"$FAKE_GH/lookup-count"
            echo "$*" >>"$FAKE_GH/lookup-queries"
            file=$FAKE_GH/lookup.json
            [[ ! -f $FAKE_GH/lookup-seq/$n ]] || file=$FAKE_GH/lookup-seq/$n
            if [[ $(head -c 6 "$file") == ERROR\  ]]; then tail -c +7 "$file" >&2; exit 1; fi
            cat "$file"
            exit "$(cat "$FAKE_GH/lookup-exit" 2>/dev/null || echo 0)"
        fi
        echo "$*" >>"$FAKE_GH/queries"
        n=$(($(cat "$FAKE_GH/graphql-count" 2>/dev/null || echo 0) + 1))
        echo "$n" >"$FAKE_GH/graphql-count"
        file=$FAKE_GH/graphql.json
        [[ ! -f $FAKE_GH/seq/$n ]] || file=$FAKE_GH/seq/$n
        if [[ $(head -c 6 "$file") == ERROR\  ]]; then tail -c +7 "$file" >&2; exit 1; fi
        cat "$file"
        [[ ! -f $FAKE_GH/next-open ]] || mv "$FAKE_GH/next-open" "$FAKE_GH/graphql.json"
        [[ ! -f $file.err ]] || cat "$file.err" >&2
        exit "$(cat "$file.exit" 2>/dev/null || echo 0)"
        ;;
    "api -X")
        method=$3
        shift 3
        asked_i=0
        [[ ${1-} != -i ]] || { shift; asked_i=1; }   # the headers are asked for; the stand-in answers without them
        path=$1
        shift
        [[ $asked_i == 0 ]] || echo "$method $path" >>"$FAKE_GH/with-headers"
        args="$*"
        # A GET answers with $FAKE_GH/get/<the last number of the path>-<annotations|logs>.
        if [[ $method == GET ]]; then
            [[ $path != --allow-escape-sequences ]] || { path=$1; shift; }
            id=${path%/*} kind=${path##*/}
            echo "$method $path" >>"$FAKE_GH/calls"
            [[ $path != *'/actions/runs?branch=main&event='* ]] || id=runs kind=${path#*event=}
            [[ $path != *'/majik.client/actions/runs?'* ]] || id=client-runs
            kind=${kind%%\?*} kind=${kind%%&*}
            if [[ -f $FAKE_GH/get/${id##*/}-$kind.err ]]; then
                cat "$FAKE_GH/get/${id##*/}-$kind" 2>/dev/null
                cat "$FAKE_GH/get/${id##*/}-$kind.err" >&2
                exit 1
            fi
            if [[ -f $FAKE_GH/get/${id##*/}-$kind ]]; then cat "$FAKE_GH/get/${id##*/}-$kind"; exit 0; fi
            echo 'HTTP 502: bad gateway' >&2
            exit 1
        fi
        echo "$method $path ${args//$'\n'/ }" >>"$FAKE_GH/calls"
        if [[ -f $FAKE_GH/limit-path && $path == "$(cat "$FAKE_GH/limit-path")" ]]; then
            left=$(cat "$FAKE_GH/limit-times" 2>/dev/null || echo 1000)
            if ((left > 0)); then
                echo $((left - 1)) >"$FAKE_GH/limit-times"
                [[ ! -f $FAKE_GH/limit-response ]] || cat "$FAKE_GH/limit-response"
                if [[ -f $FAKE_GH/limit-response ]]; then echo 'gh: refused' >&2; else echo 'HTTP 429: secondary rate limit' >&2; fi
                exit 1
            fi
        fi
        if [[ -f $FAKE_GH/fail-path && $path == "$(cat "$FAKE_GH/fail-path")" ]]; then
            cat "$FAKE_GH/fail-message" >&2
            exit 1
        fi
        ;;
    "label create")
        echo "label create $*" >>"$FAKE_GH/calls"
        if [[ -f $FAKE_GH/create-limit ]]; then echo 'HTTP 403: API rate limit exceeded' >&2; exit 1; fi
        ;;
    "pr merge")
        # $FAKE_GH/merge-fail holds the message of a failed merge; $FAKE_GH/merge-limit a rate limit.
        shift 2
        echo "pr merge $*" >>"$FAKE_GH/calls"
        if [[ -f $FAKE_GH/merge-limit ]]; then echo 'HTTP 429: secondary rate limit' >&2; exit 1; fi
        if [[ -f $FAKE_GH/merge-fail ]]; then cat "$FAKE_GH/merge-fail" >&2; exit 1; fi
        ;;
    *) echo "unexpected: gh $*" >&2; exit 1 ;;
esac
EOF
cat >"$T/bin/pr-refresh" <<'EOF'
#!/usr/bin/env bash
# Prints the line of $FAKE_GH/refresh-<PR> (nothing when there is none), after
# $FAKE_GH/refresh-delay-<PR> seconds.
# The three modes of a draft refresh (#6178): --prepare writes the result of the job to
# <jobs dir>/<job>/result from $FAKE_GH/prepare-<PR> (key=value lines: outcome, kind, reason,
# candidate, files, what; prepared by default) after $FAKE_GH/prepare-delay-<PR> seconds;
# --publish prints $FAKE_GH/publish-<PR> (REFRESHED ... (published <candidate>) by default)
# with $FAKE_GH/publish-stderr-<PR> on stderr; --discard removes the job. $FAKE_GH/spans
# says when each prepare started and ended.
# A SHA in $FAKE_GH/prepare-current-<PR> is already held by that draft.
echo "refresh $*" >>"$FAKE_GH/calls"
if [[ $1 == --jobs-dir ]]; then
    dir=$2 mode=$3 job=$4 pr=$5
    case $mode in
        --prepare)
            branch=$6 head=$7 main=$8
            echo "start $pr" >>"$FAKE_GH/spans"
            if [[ -f $FAKE_GH/prepare-hang-$pr ]]; then
                mkdir -p "$dir/$job"
                bash -c 'sleep 8; touch "$FAKE_GH/prepare-survived"' &
                echo "$!" >"$FAKE_GH/prepare-grandchild"
                wait
            fi
            [[ ! -f $FAKE_GH/prepare-delay-$pr ]] || sleep "$(cat "$FAKE_GH/prepare-delay-$pr")"
            mkdir -p "$dir/$job"
            declare -A r=([outcome]=prepared [kind]=refreshed [reason]=- [candidate]=cccccccccccccccccccccccccccccccccccccccc [files]=- [what]=-)
            if [[ -f $FAKE_GH/prepare-$pr ]]; then
                while IFS='=' read -r k v; do r[$k]=$v; done <"$FAKE_GH/prepare-$pr"
            fi
            if [[ -f $FAKE_GH/prepare-current-$pr && $main == "$(<"$FAKE_GH/prepare-current-$pr")" ]]; then
                r[outcome]=current r[kind]=- r[candidate]=-
            fi
            if [[ -f $FAKE_GH/prepare-nothing-$pr ]]; then
                echo "end $pr" >>"$FAKE_GH/spans"
                exit 1
            fi
            {
                printf 'version\t1\njob\t%s\npr\t%s\nbranch\t%s\nhead\t%s\nmain\t%s\ntime\t%s\n' "$job" "$pr" "$branch" "$head" "$main" "${SHEPHERD_NOW:-1800000000}"
                printf 'outcome\t%s\nkind\t%s\nreason\t%s\ncandidate\t%s\nfiles\t%s\nwhat\t%s\n' "${r[outcome]}" "${r[kind]}" "${r[reason]}" "${r[candidate]}" "${r[files]}" "${r[what]}"
            } >"$dir/$job/result.tmp" && mv "$dir/$job/result.tmp" "$dir/$job/result"
            echo "end $pr" >>"$FAKE_GH/spans"
            if [[ ${r[outcome]} == current ]]; then
                echo "SKIPPED $pr (up to date with main)"
            else
                echo "PREPARED $pr (${r[kind]}; ${r[candidate]})"
            fi
            exit 0 ;;
        --publish)
            [[ ! -f $FAKE_GH/publish-stops-$pr ]] || kill -TERM "$(head -1 "${dir%/jobs}/pid")"
            [[ ! -f $FAKE_GH/publish-stderr-$pr ]] || cat "$FAKE_GH/publish-stderr-$pr" >&2
            if [[ -f $FAKE_GH/publish-$pr ]]; then cat "$FAKE_GH/publish-$pr"; else
                echo "REFRESHED $pr (published $(awk -F'\t' '$1 == "candidate" { print $2 }' "$dir/$job/result"))"
            fi
            exit 0 ;;
        --discard)
            rm -rf "${dir:?}/$job"
            echo "DISCARDED $job"
            exit 0 ;;
    esac
fi
pr=${@: -1}
if [[ -f $FAKE_GH/refresh-error ]]; then
    cat "$FAKE_GH/refresh-error" >&2
    exit 1
fi
if [[ -f $FAKE_GH/refresh-block-$pr ]]; then
    deadline=$((SECONDS + 30))
    until [[ -f $FAKE_GH/refresh-release ]]; do
        ((SECONDS < deadline)) || exit 1
        sleep 0.05
    done
fi
if [[ -f $FAKE_GH/refresh-delay-$pr ]]; then
    delay=$(cat "$FAKE_GH/refresh-delay-$pr")
    # In the interrupted-refresh case TERM must not orphan a separate sleep.
    [[ -f $FAKE_GH/refresh-$pr ]] || exec sleep "$delay"
    sleep "$delay"
fi
[[ ! -f $FAKE_GH/refresh-$pr ]] || cat "$FAKE_GH/refresh-$pr"
EOF
cat >"$T/bin/sleepstub" <<'EOF'
#!/usr/bin/env bash
# A loop never ends by itself: the wait after pass number $FAKE_GH/stop-after
# sends it the signal to stop. $FAKE_GH/on-sleep/<n> runs during the n-th wait,
# to change what the next pass finds. The 1 s after a write is no wait.
echo "$*" >>"$FAKE_GH/sleeps"
[[ $1 != 1 ]] || exit 0
# A draft's preparation is a child of the loop that the next pass looks for: wait until it
# is over (except when $FAKE_GH/no-child-wait says the test wants it running).
if [[ ! -f $FAKE_GH/no-child-wait ]]; then
    for marker in "$SHEPHERD_DIR"/drafting/*; do
        [[ -f $marker ]] || continue
        child=$(tail -1 "$marker")
        deadline=$((SECONDS + 30))
        while kill -0 "$child" 2>/dev/null; do
            if ((SECONDS >= deadline)); then
                echo "draft worker $child for PR ${marker##*/}" >"$FAKE_GH/timed-out"
                kill -TERM "$PPID"
                exit 1
            fi
            sleep 0.1
        done
    done
fi
n=$(($(cat "$FAKE_GH/naps" 2>/dev/null || echo 0) + 1))
echo "$n" >"$FAKE_GH/naps"
[[ ! -f $FAKE_GH/on-sleep/$n ]] || source "$FAKE_GH/on-sleep/$n"
((n < $(cat "$FAKE_GH/stop-after" 2>/dev/null || echo 20))) || kill -TERM "$PPID"
EOF
chmod +x "$T/bin/gh" "$T/bin/pr-refresh" "$T/bin/sleepstub"
export PATH="$T/bin:$PATH" FAKE_GH=$T/gh
export SHEPHERD_REFRESH=$T/bin/pr-refresh SHEPHERD_SLEEP=$T/bin/sleepstub SHEPHERD_STATE=$T/state
export SHEPHERD_PRUNE_GIB=0 SHEPHERD_WAKE_GIB=0
export SHEPHERD_DIR=$T/dir
export MAJIK_COMMANDER_STATE=$T/commander # never this machine's own refresh
export SHEPHERD_WORKFLOWS=$T/workflows    # empty but in the cases of the scheduled runs
export SHEPHERD_CLIENT_REPO=              # none but in the cases of the client's scheduled runs
# No fixtures, so no refresh is started but by the cases that make the folder; and never the real script.
export MAJIK_COMMANDER_FIXTURES=$T/fixtures SHEPHERD_COMMANDER=$T/bin/commander
NOW=1800000000

# world <spec> [main] — the pull requests GraphQL answers, from a JSON list. Each entry:
# n; draft; auto; queue; queue_state; position; labels; mergeable; mss; committed (seconds ago); updated;
# contexts ([name, status, conclusion]); comments (a body, or [body, posted seconds ago,
# edited seconds ago], or {body, posted, assoc} for an author association other than
# MEMBER); event ([type, reason, seconds ago]); labelled ([label, seconds ago]);
# statuses ([context, state, seconds ago]); a context may end in "seconds ago it completed"
# (now, when absent), then "seconds ago it started". ci_runs are
# [run number, suite conclusion, seconds ago it began, contexts], then the workflow's name.
# drafted (seconds since the last conversion to draft; absent when it never happened).
# by (the account GitHub reports for the head's author, and committer unless committed_by);
# since ([type, seconds ago, reason] of the events that cancel an approval; a removal of
# event by default, null for none answered).
cat >"$T/world.py" <<'EOF'
import json, sys
from datetime import datetime, timezone
now = int(sys.argv[1])
def iso(ago):
    return datetime.fromtimestamp(now - ago, timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')
def check(fields, suite=None):
    name, status, conclusion, *times = fields
    # A trailing text is the job's id, for the reads of its annotations and log.
    job = times.pop() if times and isinstance(times[-1], str) else None
    return {'name': name, 'status': status, 'conclusion': conclusion, 'databaseId': job,
            'completedAt': iso(times[0] if times else 0) if status == 'COMPLETED' else None,
            'startedAt': iso(times[1]) if len(times) > 1 else None,
            'checkSuite': suite}
nodes = []
for p in json.load(sys.stdin):
    contexts = [check(fields) for fields in p.get('contexts', [])]
    for number, conclusion, ago, jobs, *workflow in p.get('ci_runs', []):
        name, path, event = (workflow + [None, None])[:3] if workflow else (None, None, None)
        flow = {'name': name, **({'resourcePath': path} if path else {})}
        run = {'runNumber': number, **({'workflow': flow} if workflow else {}), **({'event': event} if event else {})}
        if 'run_id' in p:
            run['url'] = 'https://github.com/Majik-Gaming/majik/actions/runs/%d' % p['run_id']
        suite = {'createdAt': iso(ago), 'status': p.get('suite_status', 'COMPLETED'),
                 'conclusion': conclusion, 'workflowRun': run}
        contexts.extend(check(fields, suite) for fields in jobs)
    for name, state, ago in p.get('statuses', []):
        contexts.append({'context': name, 'state': state, 'createdAt': iso(ago)})
    comments = []
    if p.get('started'):
        comments.append({'body': '<!-- review:start -->', 'authorAssociation': 'MEMBER',
                         'author': {'login':p.get('starter','reviewer')}, 'createdAt': iso(120000), 'updatedAt': iso(120000),
                         'lastEditedAt': None, 'isMinimized': False})
    for c in p.get('comments', []):
        assoc = 'MEMBER'
        if isinstance(c, dict):
            body, posted, edited, assoc = c['body'], c.get('posted', 100000), c.get('posted', 100000), c.get('assoc', 'MEMBER')
        else:
            body, posted, edited = (c, 100000, 100000) if isinstance(c, str) else (c[0], c[1], c[-1])
        comments.append({'id': p.get('review_id', 'c'), 'body': body, 'createdAt': iso(posted), 'updatedAt': iso(edited), 'authorAssociation': assoc,
                         'author': {'login': 'reviewer'}, 'lastEditedAt': iso(edited) if posted != edited else None,
                         'isMinimized': False})
    event = p.get('event')
    events = []
    removals = [{'createdAt': iso(ago)} for ago in p.get('removed_before', [])]
    if event and event[0] == 'REMOVED':
        events = [{'__typename': 'RemovedFromMergeQueueEvent', 'reason': event[1], 'createdAt': iso(event[2])}]
    elif event:
        events = [{'__typename': 'AddedToMergeQueueEvent'}]
    if 'since' in p:
        since = p['since'] and [{'__typename': t, 'createdAt': iso(ago), **({'reason': r[0]} if r else {})} for t, ago, *r in p['since']]
    else:
        since = events if event and event[0] == 'REMOVED' else []
    def user(login):
        return {'user': {'login': login} if login else None}
    nodes.append({
        **({'since': {'nodes': since}} if since is not None else {}),
        'number': p['n'], 'title': 't', 'headRefOid': p.get('sha', '%040d' % p['n']),
        'headRefName': p.get('branch', 'branch-%d' % p['n']), 'baseRefOid': p.get('base_oid', 'b' * 40),
        'baseRefName': p.get('base', 'main'), 'isMergeQueueEnabled': p.get('enabled', True),
        'isCrossRepository': p.get('fork', False),
        'labelled': {'nodes': [{'id': p.get('label_id', 'l'), 'createdAt': iso(ago), 'label': {'name': name}} for name, ago in p.get('labelled', [['hold', 150000]])]},
        'changes': {'nodes': [{'__typename':'HeadRefForcePushedEvent', 'createdAt':iso(p['force'])}] if 'force' in p else events if event and event[0] == 'REMOVED' else []},
        'isDraft': p.get('draft', False), 'mergeable': p.get('mergeable', 'MERGEABLE'),
        'mergeStateStatus': p.get('mss', 'BLOCKED'), 'updatedAt': iso(p.get('updated', 100000)),
        'labels': {'pageInfo': {'hasNextPage': p.get('more_labels', False)}, 'nodes': [{'name': x} for x in p.get('labels', [])]},
        'autoMergeRequest': {'enabledAt': iso(0)} if p.get('auto') else None,
        'mergeQueueEntry': {'state': p.get('queue_state', 'QUEUED'), 'position': p.get('position', 1)} if p.get('queue') else None,
        'comments': {'pageInfo': {'hasPreviousPage': p.get('more_comments', False)}, 'nodes': comments},
        'body': p.get('body',''), 'builderCommits': {'nodes': []},
        'changedFiles': p.get('changed_files', 1),
        'files': {'pageInfo': {'hasNextPage': p.get('changed_files', 1) > 100, 'endCursor': 'first-page'},
                  'nodes': [{'path': 'docs/%d.md' % i, 'changeType': 'MODIFIED'}
                            for i in range(min(p['changed_files'], 100))] if 'changed_files' in p
                           else [{'path': 'README.md', 'changeType': 'MODIFIED'}]},
        'timelineItems': {'nodes': events},
        'removals': {'nodes': (removals + [{'createdAt': iso(event[2])}] if event and event[0] == 'REMOVED' else removals)[-2:]},
        'drafted': {'nodes': [{'createdAt': iso(p['drafted'])}] if 'drafted' in p else []},
        'commits': {'nodes': [{'commit': {'author': user(p.get('by')), 'committer': user(p.get('committed_by', p.get('by'))), 'oid': p.get('check_sha', p.get('sha', '%040d' % p['n'])), 'committedDate': iso(p.get('committed', 100000)), 'pushedDate': None,
            'statusCheckRollup': {'contexts': {'nodes': contexts, 'pageInfo': {'hasNextPage': p.get('more_checks', False)}}} if contexts else None}}]},
    })
main = sys.argv[2]
print(json.dumps({'data': {'repository': {'mainRef': {'target': {'oid': main}} if main else None,
                                        'pullRequests': {'pageInfo': {'hasNextPage': False}, 'nodes': nodes}}}}))
EOF
PY=$(command -v python || command -v python3)
# baseRefOid stays at the last PR update when the repository's main moves.
world() { printf '%s' "$1" | "$PY" "$T/world.py" "$NOW" "${2-bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb}" >"$FAKE_GH/graphql.json"; }

# fresh — nothing recorded, nothing answered
fresh() { rm -rf "$FAKE_GH" "$T/state" "$T/dir" "$T/commander"; mkdir -p "$FAKE_GH/seq" "$FAKE_GH/lookup-seq" "$FAKE_GH/on-sleep"; }
# Bound foreground calls too: --stop itself can wait for a stuck loop.
run_shepherd() {
    local began=$SECONDS
    SHEPHERD_NOW=$NOW timeout -k 3 45 "$@" >"$T/stdout" 2>"$T/stderr"
    CODE=$?
    [[ ! -s $FAKE_GH/timed-out ]] || timed_out "$(<"$FAKE_GH/timed-out")"
    if ((CODE == 124 || (CODE == 137 && SECONDS - began >= 45))); then
        timed_out "$*"
    fi
    OUT=$(<"$T/stdout")
    OUT=${OUT//$'\r'/}
}
shep() { run_shepherd bash "$here/pr-shepherd.sh" "$@"; }
now_is() { NOW=$1; }
# loop <passes> <args> — a loop that is told to stop after that many passes
loop() {
    local passes=$1
    shift
    echo "$passes" >"$FAKE_GH/stop-after"
    rm -f "$FAKE_GH/naps"
    shep --loop "$@"
}
# the events file without the times and the STOPPED lines, joined by "|"
events() { sed -E 's/^[^ ]+ //; /^STOPPED /d' "$T/dir/events" 2>/dev/null | paste -sd'|' -; }
events_are() { [[ $(events) == "$1" ]]; }
event_count() { sed -E 's/^[^ ]+ //' "$T/dir/events" 2>/dev/null | grep -c -- "^$1" || true; }

# Contexts of a pull request in the shapes CI gives.
CI_RUNNING='[["dco","COMPLETED","SUCCESS"],["core-tests (engine)","IN_PROGRESS",""],["api-tests (rest)","IN_PROGRESS",""],["bot-server-gate (gate)","IN_PROGRESS",""],["submit-nuget","COMPLETED","SUCCESS"]]'
CI_GREEN='[["dco","COMPLETED","SUCCESS"],["core-tests (engine)","COMPLETED","SUCCESS"],["api-tests (rest)","COMPLETED","SUCCESS"],["bot-server-gate (gate)","COMPLETED","SUCCESS"],["build-test","COMPLETED","SUCCESS"],["gate-allow-list-item","COMPLETED","SKIPPED"]]'
CI_NO_BUILD_TEST='[["dco","COMPLETED","SUCCESS"],["core-tests (engine)","COMPLETED","SUCCESS"],["api-tests (rest)","COMPLETED","SUCCESS"],["bot-server-gate (gate)","COMPLETED","SUCCESS"]]'
CI_RED='[["dco","COMPLETED","SUCCESS"],["core-tests (engine)","COMPLETED","FAILURE"],["api-tests (rest)","IN_PROGRESS",""],["bot-server-gate (gate)","COMPLETED","FAILURE"],["security/snyk","COMPLETED","FAILURE"]]'
SIDE_ONLY='[["submit-nuget","COMPLETED","SUCCESS"],["auto-merge","COMPLETED","SKIPPED"]]'

# These cases can run on their own while changing the watcher.
gap_job() {
    local job=$1 kind=$2 step=$3 conclusion=${4:-failure}
    printf '%s\t%s\t%s\n' "$job" "$conclusion" "$step" >"$FAKE_GH/get/700-jobs"
    cp "$here/fixtures/pr-shepherd/$kind.txt" "$FAKE_GH/get/$job-logs"
    : >"$FAKE_GH/get/$job-annotations"
}

gap_red() {
    local job=$1 conclusion=$2 suite=$3 sha=$4
    world '[{"n":746,"sha":"'"$sha"'","started":true,"labels":["hold"],"run_id":700,
             "suite_status":"'"$suite"'","comments":["<!-- review:approved '"$sha"' -->"],
             "ci_runs":[[1,"FAILURE",700,[["bot-server-gate (guards-api-families-products)","COMPLETED","'"$conclusion"'",0,"'"$job"'"],
             ["build-test","COMPLETED","FAILURE"]],"CI",".github/workflows/ci.yml","pull_request"]],
             "contexts":[["dco","COMPLETED","SUCCESS"],["client-contract","COMPLETED","SUCCESS"]]}]'
}

gap_loss() {
    fresh
    mkdir -p "$FAKE_GH/get"
    local sha=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
    gap_job 801 runner-shutdown false
    gap_red 801 FAILURE IN_PROGRESS "$sha"
    loop 1
    check "runner loss: a run still going is untouched" uncalled rerun
    gap_red 801 FAILURE COMPLETED "$sha"
    loop 2
    check "runner loss: rerun failed jobs once after completion" test "$(count_calls 'POST repos/Majik-Gaming/majik/actions/runs/700/rerun-failed-jobs')" == 1
    check "runner loss: say which job lost its machine" test "$(event_count 'RERUN 746 guards-api-families-products lost its machine')" == 1
    loop 1
    check "runner loss: a restart does not repeat the same attempt" test "$(count_calls 'POST repos/Majik-Gaming/majik/actions/runs/700/rerun-failed-jobs')" == 1
    check "runner loss: old attempt is not reported as a second loss" test "$(event_count 'WAKE 746 NEEDS-AGENT: ')" == 0
    gap_job 802 runner-shutdown false
    gap_red 802 FAILURE COMPLETED "$sha"
    loop 2
    check "runner loss: a second loss is reported once" test "$(event_count 'WAKE 746 NEEDS-AGENT: guards-api-families-products lost its machine again')" == 1
    check "runner loss: a second loss does not rerun a job" test "$(count_calls 'POST repos/Majik-Gaming/majik/actions/runs/700/rerun-failed-jobs')" == 1
    world '[{"n":746,"sha":"'"$sha"'","started":true,"labels":["hold"],
             "comments":["<!-- review:approved '"$sha"' -->"],"contexts":'"${CI_GREEN%]}"',["client-contract","COMPLETED","SUCCESS"],["bot-server-gate (guards-api-families-products)","COMPLETED","SUCCESS"]]}]'
    loop 1
    check "runner loss: the green retry can enqueue the original approved head" called "pr merge 746 -R Majik-Gaming/majik --squash --auto --match-head-commit $sha"

    fresh
    mkdir -p "$FAKE_GH/get"
    gap_job 803 time-limit false cancelled
    cp "$here/fixtures/pr-shepherd/time-limit-annotation.txt" "$FAKE_GH/get/803-annotations"
    gap_red 803 CANCELLED COMPLETED "$sha"
    loop 2
    check "runner loss: a job time limit does not trigger this retry" uncalled 'rerun-failed-jobs'
    check "runner loss: it examined the timeout annotation" called 'check-runs/803/annotations'

    fresh
    mkdir -p "$FAKE_GH/get"
    gap_job 804 test-failed false
    cat "$here/fixtures/pr-shepherd/runner-shutdown.txt" >>"$FAKE_GH/get/804-logs"
    gap_red 804 FAILURE COMPLETED "$sha"
    loop 2
    check "runner loss: a failed test precludes retry even alongside the shutdown message" uncalled 'rerun-failed-jobs'
    check "runner loss: a genuine red check follows the usual approval path" \
        test "$(event_count 'NOT-ENQUEUED 746 checks failed on the approved head')" == 1
    check "runner loss: a classified test failure is read once" test "$(count_calls 'actions/jobs/804/logs')" == 1

    fresh
    mkdir -p "$FAKE_GH/get"
    gap_job 805 time-limit false
    gap_red 805 FAILURE COMPLETED "$sha"
    loop 1
    check "runner loss: a failed job with no failed step can retry without the shutdown message" \
        test "$(event_count 'RERUN 746 guards-api-families-products lost its machine')" == 1
    gap_job 806 runner-shutdown true cancelled
    gap_red 806 CANCELLED COMPLETED bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
    loop 1
    check "runner loss: a new head is eligible for its own retry" test "$(count_calls 'rerun-failed-jobs')" == 2
}

# gap_checks <draft> <job rows> — PR 746 with one CI run of those jobs, still going.
gap_checks() {
    world '[{"n":746,"sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","started":true,"draft":'"$1"',"run_id":700,
             "suite_status":"IN_PROGRESS","ci_runs":[[1,"",700,['"$2"'],"CI",".github/workflows/ci.yml","pull_request"]],
             "contexts":[["dco","COMPLETED","SUCCESS"]]}]'
}

# A retry that does not end, is not confirmed or cannot be judged must not silence anything.
gap_loss_waits() {
    local clock=$NOW sha=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
    local job='bot-server-gate (guards-api-families-products)'
    local late='WAKE 746 NEEDS-AGENT: guards-api-families-products lost its machine; the retry has not finished'
    local red='NOT-ENQUEUED 746 checks failed on the approved head'

    fresh
    mkdir -p "$FAKE_GH/get"
    gap_job 801 runner-shutdown false
    gap_red 801 FAILURE COMPLETED "$sha"
    loop 2
    now_is "$((clock + 30 * 60))"
    loop 2
    check "runner wait: no word while the retry is young" test "$(event_count "$late")" == 0
    check "runner wait: nor a red for the attempt that is being repeated" test "$(event_count "$red")" == 0
    now_is "$((clock + 61 * 60))"
    loop 2
    loop 1
    check "runner wait: a new attempt that never shows is said once" test "$(event_count "$late")" == 1
    check "runner wait: and its red check is no longer held back" test "$(event_count "$red")" == 1
    now_is "$clock"

    fresh
    mkdir -p "$FAKE_GH/get"
    gap_job 801 runner-shutdown false
    gap_red 801 FAILURE COMPLETED "$sha"
    loop 1
    gap_checks false '["'"$job"'","QUEUED","",0,"802"]'
    now_is "$((clock + 30 * 60))"
    loop 1
    check "runner wait: a queued retry gets its hour" test "$(event_count "$late")" == 0
    now_is "$((clock + 61 * 60))"
    loop 2
    loop 1
    check "runner wait: a retry queued for an hour is said once" test "$(event_count "$late")" == 1
    now_is "$clock"

    fresh
    mkdir -p "$FAKE_GH/get"
    gap_job 801 runner-shutdown false
    gap_red 801 FAILURE COMPLETED "$sha"
    loop 1
    gap_checks false '["'"$job"'","COMPLETED","SUCCESS",0,"802"]'
    loop 1
    now_is "$((clock + 3 * 60 * 60))"
    gap_checks false '["'"$job"'","IN_PROGRESS","",0,"803"]'
    loop 1
    check "runner wait: a retry that ended is not waited for again" test "$(event_count "$late")" == 0
    now_is "$clock"

    fresh
    mkdir -p "$FAKE_GH/get"
    gap_job 801 runner-shutdown false
    gap_red 801 FAILURE COMPLETED "$sha"
    loop 1
    gap_job 802 runner-shutdown false
    world '[{"n":746,"sha":"'"$sha"'","started":true,"draft":true,"run_id":700,
             "ci_runs":[[1,"FAILURE",700,[["'"$job"'","COMPLETED","FAILURE",0,"802"]],"CI",".github/workflows/ci.yml","pull_request"],
             [1,"",701,[["api-tests (rest)","IN_PROGRESS","",0,"810"]],"Other",".github/workflows/other.yml","push"]],
             "contexts":[["dco","COMPLETED","SUCCESS"]]}]'
    loop 2
    check "runner wait: the second loss is said" test "$(event_count 'WAKE 746 NEEDS-AGENT: guards-api-families-products lost its machine again')" == 1
    world '[{"n":746,"sha":"'"$sha"'","started":true,"draft":true,"run_id":700,
             "ci_runs":[[1,"FAILURE",700,[["'"$job"'","COMPLETED","FAILURE",0,"802"]],"CI",".github/workflows/ci.yml","pull_request"],
             [1,"FAILURE",701,[["api-tests (rest)","COMPLETED","FAILURE",0,"810"]],"Other",".github/workflows/other.yml","push"]],
             "contexts":[["dco","COMPLETED","SUCCESS"],["build-test","COMPLETED","FAILURE"]]}]'
    loop 2
    check "runner wait: a later real failure is still said after a second loss" test "$(event_count 'RED 746 .*api-tests (rest)')" == 1

    fresh
    mkdir -p "$FAKE_GH/get"
    gap_job 801 runner-shutdown false
    gap_red 801 FAILURE COMPLETED "$sha"
    printf '%s' repos/Majik-Gaming/majik/actions/runs/700/rerun-failed-jobs >"$FAKE_GH/fail-path"
    echo 'HTTP 403: Resource not accessible' >"$FAKE_GH/fail-message"
    loop 3
    check "runner wait: an unconfirmed retry is said once" test "$(event_count 'WAKE 746 NEEDS-AGENT: guards-api-families-products lost its machine; GitHub did not confirm')" == 1
    check "runner wait: and is not sent again" test "$(count_calls 'POST repos/Majik-Gaming/majik/actions/runs/700/rerun-failed-jobs')" == 1
    check "runner wait: and does not hold the red check back" test "$(event_count "$red")" == 1

    # What cannot be read is tried three times, five minutes apart, and not for ever.
    local broken i
    for broken in 801-logs 700-jobs; do
        fresh
        mkdir -p "$FAKE_GH/get"
        gap_job 801 runner-shutdown false
        echo 'HTTP 404: Not Found' >"$FAKE_GH/get/$broken.err"
        : >"$FAKE_GH/get/$broken"
        gap_red 801 FAILURE COMPLETED "$sha"
        for i in 0 1 2 3 4 5; do
            now_is "$((clock + i * 301))"
            loop 1
        done
        check "runner wait ($broken): the jobs of the run are asked for three times at most" \
            test "$(count_calls 'actions/runs/700/jobs')" == 3
        check "runner wait ($broken): the red check is said all the same" test "$(event_count "$red")" == 1
        now_is "$clock"
    done
}

gap_hold() {
    local clock=$NOW sha=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
    fresh
    world '[{"n":747,"sha":"'"$sha"'","started":true,"labels":["hold"],"labelled":[["hold",1]],
             "comments":[["<!-- review:approved '"$sha"' -->",100,100]],"committed":200}]'
    loop 1
    now_is "$((clock + 47 * 60))"
    loop 2
    check "approved hold: no 45 minute inactivity wake" test "$(event_count 'WAKE 747 ')" == 0
    printf 'quiet:747:%s %s\n' "$sha" "$NOW" >>"$T/state" # an old watcher may already have woken
    now_is "$((clock + 12 * 60 * 60))"
    loop 2
    check "approved hold: one wake after 12 hours, even after restart" test "$(event_count 'WAKE 747 hold, approved head .*still waiting to land')" == 1
    loop 1
    check "approved hold: the 12 hour wake persists" test "$(event_count 'WAKE 747 hold, approved head .*still waiting to land')" == 1
    world '[{"n":747,"sha":"'"$sha"'","started":true,"labels":["hold"],"labelled":[["hold",60]],
             "comments":[["<!-- review:approved '"$sha"' -->",100,100]],"committed":200,
             "contexts":'"${CI_GREEN%]}"',["client-contract","COMPLETED","SUCCESS"]]}]'
    loop 1
    check "approved hold: the later hold still blocks enqueue even when green" uncalled 'pr merge'

    local pushed_at=$NOW
    world '[{"n":747,"sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","labels":["hold"],"started":true,
             "comments":[["<!-- review:approved '"$sha"' -->",100,100]],"committed":0}]'
    loop 1
    now_is "$((pushed_at + 46 * 60))"
    loop 2
    check "approved hold: the new unapproved head still wakes at 45 minutes" \
        test "$(event_count 'WAKE 747 hold, no activity for 46 min')" == 1
    now_is "$clock"

    # Enqueued once, taken out of the queue and held: the watcher will not enqueue it again.
    fresh
    printf 'enqueued:747:%s %s\n' "$sha" "$NOW" >"$T/state"
    world '[{"n":747,"sha":"'"$sha"'","started":true,"labels":["hold"],"labelled":[["hold",1]],
             "comments":[["<!-- review:approved '"$sha"' -->",100,100]],"committed":200}]'
    loop 1
    now_is "$((clock + 13 * 60 * 60))"
    loop 2
    check "approved hold: a head already enqueued once is not forgotten" \
        test "$(event_count 'WAKE 747 hold, approved head .*still waiting to land')" == 1
    now_is "$clock"
}

gap_routes() {
    fresh
    world '[{"n":748,"draft":true,"changed_files":101,"contexts":'"$CI_GREEN"'}]'
    printf '[{"data":{"repository":{"pullRequest":{"headRefOid":"%040d","baseRefOid":"%s","changedFiles":101,"files":{"pageInfo":{"hasNextPage":false},"nodes":[{"path":"docs/last.md","changeType":"ADDED"}]}}}}}]\n' \
        748 bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb >"$FAKE_GH/files"
    loop 2
    check "file list: a complete 101-file change with no matching route goes to the reviewer" \
        test "$(event_count 'READY 748 .*route reviewer')" == 1
    check "file list: only one extra read for a ready head" test "$(wc -l <"$FAKE_GH/file-queries")" == 1

    fresh
    world '[{"n":748,"draft":true,"changed_files":101,"contexts":'"$CI_RUNNING"'}]'
    loop 2
    check "file list: a head that is not ready costs no extra read" test ! -e "$FAKE_GH/file-queries"
    world '[{"n":748,"draft":true,"changed_files":101,"contexts":'"$CI_GREEN"'}]'
    local base=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb sha
    sha=$(printf '%040d' 748)
    printf '[{"data":{"repository":{"pullRequest":{"headRefOid":"%s","baseRefOid":"%s","changedFiles":101,"files":{"pageInfo":{"hasNextPage":false},"nodes":[{"path":"Majik.Core.Api/Facade.cs","changeType":"ADDED"}]}}}}}]\n' \
        "$sha" "$base" >"$FAKE_GH/files"
    loop 1
    check "file list: a path on the second page still picks the architect route" \
        test "$(event_count 'READY 748 .*the engine API the client uses: Majik.Core.Api/Facade.cs')" == 1

    fresh
    world '[{"n":748,"draft":true,"changed_files":102,"contexts":'"$CI_GREEN"'}]'
    printf '[{"data":{"repository":{"pullRequest":{"headRefOid":"%s","baseRefOid":"%s","changedFiles":102,"files":{"pageInfo":{"hasNextPage":false},"nodes":[{"path":"docs/last.md","changeType":"ADDED"}]}}}}}]\n' \
        "$sha" "$base" >"$FAKE_GH/files"
    loop 1
    check "file list: a final page count below GitHub's total routes conservatively" \
        test "$(event_count 'READY 748 .*route architect (more changed files')" == 1

    fresh
    world '[{"n":748,"draft":true,"changed_files":101,"contexts":'"$CI_GREEN"'}]'
    sed -e "s/$sha/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/" -e 's/102/101/g' \
        <<<"$(printf '[{"data":{"repository":{"pullRequest":{"headRefOid":"%s","baseRefOid":"%s","changedFiles":102,"files":{"pageInfo":{"hasNextPage":false},"nodes":[{"path":"docs/last.md","changeType":"ADDED"}]}}}}}]' "$sha" "$base")" >"$FAKE_GH/files"
    loop 1
    check "file list: an otherwise complete page of a different head is refused" \
        test "$(event_count 'READY 748 .*route architect (more changed files')" == 1

    fresh
    local checkout=$T/large-diff
    git init -q "$checkout"
    mkdir -p "$checkout/tools"
    cp "$here/pr-shepherd.sh" "$checkout/tools/"
    read -r base sha <<<"$("$PY" - "$checkout" <<'PY'
import os, subprocess, sys
env = dict(os.environ, GIT_AUTHOR_NAME='Test', GIT_AUTHOR_EMAIL='test@example.invalid',
           GIT_COMMITTER_NAME='Test', GIT_COMMITTER_EMAIL='test@example.invalid')
def git(*args, data=b''):
    return subprocess.check_output(['git', '-C', sys.argv[1], *args], input=data, env=env).strip().decode()
empty = git('mktree')
base = git('commit-tree', empty, '-m', 'base')
blob = git('hash-object', '-w', '--stdin', data=b'fixture')
spec = ''.join(f'100644 blob {blob}\tfile-{i:04}.txt\n' for i in range(3001))
head = git('commit-tree', git('mktree', data=spec.encode()), '-p', base, '-m', 'head')
print(base, head)
PY
)"
    world '[{"n":748,"draft":true,"changed_files":3001,"base_oid":"'"$base"'","sha":"'"$sha"'","contexts":'"$CI_GREEN"'}]'
    # A variable that points git elsewhere does not choose what is compared.
    GIT_OBJECT_DIRECTORY=$T/nowhere SHEPHERD_ROUTES=$here/review-routes.txt \
        run_shepherd bash "$checkout/tools/pr-shepherd.sh" --once
    check "file list: over 3000 paths use the complete diff between pinned local commits" has '748 READY draft is green: ready for review'
    check "file list: the complete local diff can select routine review" has 'route reviewer'
    check "file list: a known API cap does not consume page requests" test ! -e "$FAKE_GH/file-queries"
}

gap_slow() {
    local record=$T/slow.json folder=$T/slow
    mkdir -p "$folder"
    cp "$repo/.github/workflows/ci-slow-legs.yml" "$folder/"
    printf '%s\n' '{"scheduled":{"ci-slow-legs.yml":{"id":1,"url":"https://github.com/Majik-Gaming/majik/actions/runs/1","created":"1","conclusion":"failure"}},"dispatch_at":2,"new":{"ci-slow-legs.yml":{"id":1,"at":1}}}' >"$record"
    local first='| job A | 10 min | 8m00s | 80% **over 70%** | [1](https://github.com/Majik-Gaming/majik/actions/runs/1) |'
    local second='| job B | 10 min | 9m00s | 3 | [2](https://github.com/Majik-Gaming/majik/actions/runs/2) |'
    local result id names
    for id in 1 2 3 4; do
        case $id in
            1) names='job A' ;;
            2|4) names='job A, job B' ;;
            3) names='job B' ;;
        esac
        {
            printf '%s\n' 'Slowest green run of each leg among the last 10 green CI runs on main, against its timeout-minutes.' \
                '| Leg | Limit | Slowest | Share | Run |'
            [[ $id == 3 ]] || printf '%s\n' "$first"
            printf '%s\n' 'Legs over 70% on 3 or more branches among the last 20 completed pull request runs.'
            if [[ $id == 1 ]]; then
                echo 'None.'
            else
                printf '%s\n' '| Leg | Limit | Slowest | Branches | Run |' "$second"
            fi
            printf '%s\n' "Legs over 70% of their limit: $names." '##[error]Process completed with exit code 1.'
        } | "$PY" -c 'import sys, zipfile
with zipfile.ZipFile(sys.argv[1], "w") as z:
    z.writestr("0_report.txt", "".join("2026-12-30T15:02:50.0000000Z " + line for line in sys.stdin))' "$T/slow-log"
        "$PY" -c 'from pathlib import Path
import json, sys
p = Path(sys.argv[1])
state = json.loads(p.read_text(encoding="utf-8"))
run = int(sys.argv[2])
state["scheduled"]["ci-slow-legs.yml"].update(id=run, created=str(run), url=f"https://github.com/Majik-Gaming/majik/actions/runs/{run}")
p.write_text(json.dumps(state), encoding="utf-8")' "$record" "$id"
        result=$("$PY" -I "$here/pr-shepherd-scheduled.py" apply "$record" "$record.next" "$folder" Majik-Gaming/majik logs "$T/slow-log" ci-slow-legs.yml)
        mv "$record.next" "$record"
        case $id in
            1) check "slow report: first red names job A with time and share" grep -q 'job A.*8m00s.*80%' <<<"$result" ;;
            2) check "slow report: staying red still names job B from the branch table" grep -q 'job B.*9m00s.*90%' <<<"$result"
               check "slow report: staying red does not repeat job A" test "${result/job A/}" == "$result" ;;
            3) check "slow report: one job drops under 70% while another stays red" test -z "$result" ;;
            4) check "slow report: a job can cross 70% again" grep -q 'job A.*8m00s.*80%' <<<"$result"
               check "slow report: another new crossing does not repeat job B" test "${result/job B/}" == "$result" ;;
        esac
    done

    # A successful dry run still reports the same over-budget jobs. It does
    # not re-arm their alerts. A later, genuinely empty report does.
    local previous="$T/slow-log" recovery
    for id in 5 6; do
        "$PY" -c 'from pathlib import Path
import json, sys
p = Path(sys.argv[1])
s = json.loads(p.read_text(encoding="utf-8"))
run, now = map(int, sys.argv[2:])
s["green"]["ci-slow-legs.yml"] = {"id": run, "created": str(run), "conclusion": "success",
                               "url": f"https://github.com/Majik-Gaming/majik/actions/runs/{run}"}
s["after"]["ci-slow-legs.yml"] = now
s["last_call"] = 0
p.write_text(json.dumps(s), encoding="utf-8")' "$record" "$id" "$((NOW + (id - 4) * 3601))"
        recovery=$("$PY" -I "$here/pr-shepherd-scheduled.py" plan "$record" "$((NOW + (id - 4) * 3601))" "$folder")
        check "slow report: inspect the possible recovery of run $id, an hour after the last read" \
            test "$recovery" == "logs $id ci-slow-legs.yml"
        if [[ $id == 6 ]]; then
            previous=$T/slow-green-log
            "$PY" -c 'import sys, zipfile
with zipfile.ZipFile(sys.argv[1], "w") as z:
    z.writestr("0_report.txt", "Slowest green run of each leg among the last 10 green CI runs on main.\n"
               "Legs over 70% on 3 or more branches among the last 20 completed pull request runs.\n"
               "None.\nLegs over 70% of their limit: none.\n")' "$previous"
        fi
        result=$("$PY" -I "$here/pr-shepherd-scheduled.py" apply "$record" "$record.next" "$folder" Majik-Gaming/majik logs "$previous" ci-slow-legs.yml)
        mv "$record.next" "$record"
        if [[ $id == 5 ]]; then
            check "slow report: a successful preview with slow jobs is not a recovery" test -z "$result"
        else
            check "slow report: a report with no slow jobs is a recovery" \
                test "$result" == 'SCHEDULED-OK ci-slow-legs.yml https://github.com/Majik-Gaming/majik/actions/runs/6'
        fi
    done
}

# A day of merges: a new red slow report before every read. The other workflows are
# listed in every turn all the same, and the report is read again at most once an hour.
gap_slow_turns() {
    local folder=$T/slow-turns record=$T/slow-turns.json i what at=$NOW pass
    rm -rf "$folder" "$record"
    mkdir -p "$folder"
    cp "$repo/.github/workflows/ci-slow-legs.yml" "$folder/"
    printf 'on:\n  schedule:\n    - cron: "1 1 * * *"\n' >"$folder/releasable-cards.yml"
    printf '%s\n' '{"reported":{"ci-slow-legs.yml":{"id":1,"cause":"failed","url":"u"}},"last_list":"schedule"}' >"$record"
    echo '{"workflow_runs":[]}' >"$T/no-runs"
    : >"$T/slow-turns.what"
    for i in 2 3 4 5 6 7 8 9 10 11 12 13; do
        at=$((at + 900))
        "$PY" -c 'from pathlib import Path
import json, sys
p = Path(sys.argv[1])
s = json.loads(p.read_text(encoding="utf-8"))
run, now = map(int, sys.argv[2:])
s.setdefault("scheduled", {})["ci-slow-legs.yml"] = {"id": run, "created": "%03d" % run, "conclusion": "failure", "url": "u"}
s.setdefault("after", {})["ci-slow-legs.yml"] = now
p.write_text(json.dumps(s), encoding="utf-8")' "$record" "$i" "$at"
        for pass in 1 2 3; do   # the passes of this quarter of an hour
            what=$("$PY" -I "$here/pr-shepherd-scheduled.py" plan "$record" "$at" "$folder" | tr -d '\r')
            [[ -n $what ]] || break
            echo "$what" >>"$T/slow-turns.what"
            case $what in
                'list '*) "$PY" -I "$here/pr-shepherd-scheduled.py" apply "$record" "$record.next" "$folder" Majik-Gaming/majik "${what#list }" "$T/no-runs" >/dev/null ;;
                'logs '*) "$PY" -I "$here/pr-shepherd-scheduled.py" apply "$record" "$record.next" "$folder" Majik-Gaming/majik logs - ci-slow-legs.yml >/dev/null ;;
            esac
            mv "$record.next" "$record"
        done
    done
    check "slow turns: a report that stays red is read again once an hour, no more" \
        test "$(grep -c '^logs ' "$T/slow-turns.what")" == 3
    check "slow turns: no listing of the other workflows gives up its turn" \
        test "$(grep -c '^list ' "$T/slow-turns.what")" == 12
}

watcher_gaps() {
    local -x SHEPHERD_WORKFLOWS=$T/no-workflows
    gap_loss
    gap_loss_waits
    gap_hold
    gap_routes
    gap_slow
    gap_slow_turns
}

if [[ ${1-} == --watcher-gaps ]]; then
    watcher_gaps
    exit "$((failures != 0))"
fi

# ---- the script keeps up with the workflows ---------------------------------------

jobs_known() (
    # shellcheck disable=SC1091  # the script under test is checked as a file of its own
    source "$here/pr-shepherd.sh"
    # every job of ci.yml but the one that only runs for an allow-list change
    # starts as a check the script reads as "CI started"
    status=0
    while read -r job; do
        [[ $job == gate-allow-list-item || $job == push ]] && continue
        grep -qE "^($CI_JOBS)( \\(|\$)" <<<"$job" || { echo "ci.yml job $job is not in CI_JOBS" >&2; status=1; }
    done < <(sed -nE 's/^  ([a-z-]+):$/\1/p' "$repo/.github/workflows/ci.yml")
    grep -qE '^  dco:$' "$repo/.github/workflows/dco.yml" || status=1
    exit $status
)
check "every job of ci.yml counts as CI having started" jobs_known

# ---- one pull request in each state -----------------------------------------------

fresh
world '[{"n":1,"queue":true,"event":["ADDED"],"contexts":'"$CI_GREEN"'}]'
shep --once
check "a queue entry is MERGING (auto-merge is cleared by the queue)" has "1 MERGING"
check "and nothing is written" test ! -s "$FAKE_GH/calls"
check "QUIET when nothing needs an agent" test "${OUT##*$'\n'}" == QUIET
check "exit 0" test "$CODE" == 0
check "one GraphQL call for every pull request" test "$(cat "$FAKE_GH/graphql-count")" == 1

fresh
world '[{"n":2,"auto":true,"committed":300,"updated":300,"contexts":'"$CI_RUNNING"'}]'
shep --once
check "checks running are WAITING" has "2 WAITING (running:"
check "and say nothing else" test "${OUT##*$'\n'}" == QUIET

fresh
world '[{"n":3,"auto":true,"committed":30,"updated":30,"contexts":[]}]'
shep --once
check "no CI 30 s after a push is within the grace period" has "3 WAITING (30 s since the push; grace 90 s)"
check "no label" uncalled "labels"

# NO-CI: nothing started for 10 minutes. A commit made long ago does not count if
# the pull request was updated (pushed) lately.
fresh
world '[{"n":4,"auto":true,"committed":3000,"updated":30,"contexts":[]}]'
shep --once
check "an old commit pushed just now is WAITING, not NO-CI" has "4 WAITING"
now_is $((NOW + 700))
world '[{"n":4,"auto":true,"committed":3700,"updated":700,"contexts":[]}]'
shep --once
check "10 minutes without any CI is NO-CI" has "4 NO-CI CI and dco never started"
check "the label is added" called "POST repos/Majik-Gaming/majik/issues/4/labels -f labels[]=needs-agent"
check "with one comment" test "$(count_calls issues/4/comments)" == 1
check "that says CI never started for the commit" called "CI never started for 0000000"
check "carries the hidden marker for the head commit" called "<!-- pr-shepherd:noci:0000000000000000000000000000000000000004 -->"
check "WAKE names the pull request" test "${OUT##*$'\n'}" == "WAKE 4"
check "the label is created on the repository" called "label create needs-agent -R Majik-Gaming/majik"
shep --once
check "a second pass for the same commit is silent" has "(reported for 0000000)"
check "no second comment" test "$(count_calls issues/4/comments)" == 1
check "and QUIET" test "${OUT##*$'\n'}" == QUIET
now_is 1800000000

# Only a side workflow ran: CI and dco never started.
fresh
world '[{"n":5,"auto":true,"mss":"BLOCKED","committed":900,"updated":900,"contexts":'"$SIDE_ONLY"'}]'
shep --once
check "only submit-nuget ran: NO-CI" has "5 NO-CI CI and dco never started"
check "WAKE 5" test "${OUT##*$'\n'}" == "WAKE 5"
# dco alone missing
fresh
world '[{"n":5,"auto":true,"committed":900,"updated":900,"contexts":[["core-tests (engine)","IN_PROGRESS",""]]}]'
shep --once
check "dco missing alone is named" has "5 NO-CI dco never started"
# a pull request nobody asked to merge is not judged
fresh
world '[{"n":6,"committed":900,"updated":900,"contexts":[]}]'
shep --once
check "no auto-merge, no queue, no label: not watched, no line" test -z "${OUT%QUIET}"
fresh
world '[{"n":6,"labels":["shepherd"],"committed":900,"updated":900,"contexts":[]}]'
shep --once
check "the label shepherd opts a pull request in" has "6 NO-CI"

# A marker already in the comments (a script run elsewhere): nothing is added.
fresh
world '[{"n":7,"auto":true,"committed":900,"updated":900,"contexts":[],"comments":["x <!-- pr-shepherd:noci:0000000000000000000000000000000000000007 -->"]}]'
shep --once
check "a comment with the marker for this commit is found" has "7 NO-CI (reported for"
check "nothing written" test ! -s "$FAKE_GH/calls"

# CI jobs done, build-test never reported.
fresh
world '[{"n":8,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_NO_BUILD_TEST"'}]'
shep --once
check "all CI jobs done and no build-test: waiting at first" has "8 WAITING (CI jobs done, waiting for build-test"
now_is $((NOW + 400))
world '[{"n":8,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_NO_BUILD_TEST"'}]'
shep --once
check "still absent 5 minutes later: NO-CI" has "8 NO-CI build-test never reported"
check "labelled" called "issues/8/labels"
now_is 1800000000

# Green and waiting for the queue, or green with nothing wanted.
fresh
world '[{"n":9,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_GREEN"'},{"n":10,"labels":["shepherd"],"committed":900,"updated":900,"contexts":'"$CI_GREEN"'}]'
shep --once
check "green with auto-merge on, not queued yet: WAITING" has "9 WAITING (green; auto-merge on, not queued yet)"
check "green, auto-merge off, watched by label: OK" has "10 OK (green; auto-merge off)"

# Green and auto-merge on, but no queue entry long after the push: STUCK.
fresh
world '[{"n":40,"auto":true,"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
echo "SKIPPED 40 (up to date with main; re-enqueued)" >"$FAKE_GH/refresh-40"
shep --once
check "green, auto-merge on, never queued for 25 minutes: STUCK, handed to pr-refresh" has "40 REFRESHED"
check "pr-refresh is asked" called "refresh --rerun-flaky 40"
check "no label when pr-refresh fixed it" uncalled "labels"
fresh
world '[{"n":41,"auto":true,"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
echo "NEEDS-AGENT 41 failed: x" >"$FAKE_GH/refresh-41"
shep --once
check "pr-refresh cannot fix a stuck pull request: labelled" called "issues/41/labels -f labels[]=needs-agent"
check "WAKE 41" test "${OUT##*$'\n'}" == "WAKE 41"
# Green, label shepherd, auto-merge off for a long time: IDLE, one comment, no refresh.
fresh
world '[{"n":42,"labels":["shepherd"],"committed":2400,"updated":2400,"contexts":'"$CI_GREEN"'}]'
shep --once
check "green with the label and auto-merge off for 40 minutes: IDLE" has "42 IDLE green for 40 min, auto-merge off"
check "labelled with one comment" test "$(count_calls issues/42/comments)" == 1
check "pr-refresh is not run (auto-merge is a person's decision)" uncalled "refresh "
shep --once
check "once for each head commit" test "$(count_calls issues/42/comments)" == 1

# A green pull request nobody queued (#173): no auto-merge, no label.
fresh
world '[{"n":50,"comments":["<!-- review:start --> Review started."],"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
shep --once
check "green, auto-merge off, no label, 25 minutes: UNQUEUED" has "50 UNQUEUED green for 25 min, auto-merge off, not queued"
check "labelled with one comment" called "issues/50/labels -f labels[]=needs-agent"
check "and WAKE 50" test "${OUT##*$'\n'}" == "WAKE 50"
check "the script never sets auto-merge or runs pr-refresh" uncalled "refresh "
check "no merge call of any kind" uncalled "pr merge"
shep --once
check "reported once for each head commit" test "$(count_calls issues/50/comments)" == 1
check "later passes say so, quietly" has "50 UNQUEUED (reported for"

fresh
world '[{"n":51,"comments":["<!-- review:start --> Review started."],"committed":600,"updated":600,"contexts":'"$CI_GREEN"'},{"n":52,"labels":["hold"],"comments":["<!-- review:start --> Review started."],"committed":3000,"updated":3000,"contexts":'"$CI_GREEN"'},{"n":53,"comments":["<!-- review:start --> Review started."],"committed":3000,"updated":3000,"contexts":'"$CI_RED"'},{"n":54,"draft":true,"comments":["<!-- review:start --> Review started."],"committed":3000,"updated":3000,"contexts":'"$CI_GREEN"'}]'
shep --once
check "green for 10 minutes only: not yet" lacks "51 "
check "label hold opts out" lacks "52 "
check "a red pull request nobody queued is not judged" lacks "53 "
check "nor is a draft" lacks "54 UNQUEUED"
check "nothing written" test ! -s "$FAKE_GH/calls"
fresh
world '[{"n":55,"committed":3000,"updated":3000,"contexts":'"$CI_RUNNING"'}]'
shep --once
check "checks still running are not UNQUEUED" lacks "55 "

# A queue entry the queue cannot build: UNMERGEABLE, acted on once it has lasted.
# pr-refresh trial-merges main (#5831); it merges cleanly: the label.
UNMERGEABLE='[{"n":56,"queue":true,"queue_state":"UNMERGEABLE","contexts":'"$CI_GREEN"'}]'
fresh
world "$UNMERGEABLE"
echo "QUEUED 56 (unmergeable, no conflict with main)" >"$FAKE_GH/refresh-56"
shep --once
check "UNMERGEABLE is seen first, not acted on at once" has "56 UNMERGEABLE (queue entry UNMERGEABLE, first seen 0 s ago)"
check "so nothing is run or written" test ! -s "$FAKE_GH/calls"
now_is $((NOW + 200))
world "$UNMERGEABLE"
shep --once
check "after 3 minutes pr-refresh is asked" called "refresh --rerun-flaky 56"
check "an entry that merges cleanly with main: the label" has "56 NEEDS-AGENT queue entry UNMERGEABLE for 200 s"
check "labelled with one comment" test "$(count_calls issues/56/comments)" == 1
check "that says so" called "it merges cleanly with main"
check "WAKE 56" test "${OUT##*$'\n'}" == "WAKE 56"
shep --once
check "and only once" test "$(count_calls issues/56/comments)" == 1
check "pr-refresh ran once" test "$(count_calls 'refresh --rerun-flaky 56')" == 1
check "later passes say so" has "56 UNMERGEABLE (reported for"
now_is "$NOW"

# unmergeable <spec> — first seen on one pass, then 200 s later
unmergeable() {
    world "$1"
    shep --once
    now_is $((NOW + 200))
    world "$1"
    shep --once
}

# Generated tables only: dequeued, refreshed and queued again by pr-refresh; no label.
fresh
echo "REGENERATED 59 (re-enqueued)(rewrote Majik.Core/CardData/Catalog/next.tsv)" >"$FAKE_GH/refresh-59"
unmergeable '[{"n":59,"queue":true,"queue_state":"UNMERGEABLE","mergeable":"CONFLICTING","contexts":'"$CI_GREEN"'}]'
check "generated tables only: REFRESHED" has "59 REFRESHED"
check "no needs-agent" uncalled "labels"
check "QUIET" test "${OUT##*$'\n'}" == QUIET
now_is 1800000000

# Any other conflict: the label, naming the files.
fresh
echo "NEEDS-AGENT 60 conflicts with main outside the generated tables: Majik.Core/Game.cs Majik.Core/Stack.cs" >"$FAKE_GH/refresh-60"
unmergeable '[{"n":60,"queue":true,"queue_state":"UNMERGEABLE","mergeable":"CONFLICTING","contexts":'"$CI_GREEN"'}]'
check "a source conflict: the label" called "issues/60/labels -f labels[]=needs-agent"
check "and the comment names the files" called "outside the generated tables: Majik.Core/Game.cs Majik.Core/Stack.cs"
check "WAKE 60" test "${OUT##*$'\n'}" == "WAKE 60"
now_is 1800000000

# pr-refresh ran but could not queue it again: the label.
fresh
echo "REGENERATED 61 (re-enqueue failed, auto-merge is still unset, see /x)" >"$FAKE_GH/refresh-61"
unmergeable '[{"n":61,"queue":true,"queue_state":"UNMERGEABLE","mergeable":"CONFLICTING","contexts":'"$CI_GREEN"'}]'
check "refreshed but not queued again: the label" called "issues/61/labels"
now_is 1800000000

# It could not do anything yet: tried again after 5 minutes, three times, then the label.
fresh
STUCK_QUEUE='[{"n":62,"queue":true,"queue_state":"UNMERGEABLE","mergeable":"CONFLICTING","contexts":'"$CI_GREEN"'}]'
echo "SKIPPED 62 (could not take it out of the merge queue, see /x)" >"$FAKE_GH/refresh-62"
unmergeable "$STUCK_QUEUE"
check "a step that failed is not labelled at once" uncalled "labels"
now_is $((NOW + 60))
shep --once
check "nor tried again a minute later" has "62 UNMERGEABLE (pr-refresh ran 60 s ago)"
for at in 600 1000 1400; do
    now_is $((1800000000 + at))
    shep --once
done
check "three tries and no more" test "$(count_calls 'refresh --rerun-flaky 62')" == 3
check "then the label" called "issues/62/labels"
now_is 1800000000

# Behind other entries and no conflict with main: they may be the conflict. Waited for.
BEHIND='[{"n":63,"queue":true,"queue_state":"UNMERGEABLE","position":2,"contexts":'"$CI_GREEN"'}]'
fresh
unmergeable "$BEHIND"
check "behind other entries, merging with main: waits for them" has "63 UNMERGEABLE (no conflict with main: waiting for the entries ahead of it)"
check "nothing is run or written" test ! -s "$FAKE_GH/calls"
now_is $((1800000000 + 3700))
echo "QUEUED 63 (unmergeable, no conflict with main)" >"$FAKE_GH/refresh-63"
shep --once
check "after an hour it is not waited for any longer" called "issues/63/labels"
now_is 1800000000
# Once it conflicts with main, the entries ahead do not matter.
fresh
echo "REGENERATED 63 (re-enqueued)" >"$FAKE_GH/refresh-63"
unmergeable '[{"n":63,"queue":true,"queue_state":"UNMERGEABLE","position":2,"mergeable":"CONFLICTING","contexts":'"$CI_GREEN"'}]'
check "behind other entries but in conflict with main: refreshed" has "63 REFRESHED"
now_is 1800000000

# An agent has it: not touched.
fresh
unmergeable '[{"n":64,"queue":true,"queue_state":"UNMERGEABLE","mergeable":"CONFLICTING","labels":["needs-agent"],"contexts":'"$CI_GREEN"'}]'
check "with needs-agent the entry is the agent's" has "64 NEEDS-AGENT (labelled needs-agent"
check "nothing is run or written" test ! -s "$FAKE_GH/calls"
now_is 1800000000

# The refresh takes it out of the queue to push. Stopped half way (nothing back
# from pr-refresh), it is out with what looks like a person's removal: the label.
ENTRY='[{"n":65,"queue":true,"queue_state":"UNMERGEABLE","mergeable":"CONFLICTING","contexts":'"$CI_GREEN"'}]'
OUTSIDE='[{"n":65,"event":["REMOVED","MANUAL",60],"contexts":'"$CI_GREEN"'}]'
fresh
unmergeable "$ENTRY"
now_is $((NOW + 100))
world "$OUTSIDE"
shep --once
check "out of the queue after a refresh that did not finish: the label" has "65 DROPPED left the merge queue during a refresh"
check "added once" test "$(count_calls issues/65/comments)" == 1
check "and WAKE 65" test "${OUT##*$'\n'}" == "WAKE 65"
shep --once
check "only once" test "$(count_calls issues/65/comments)" == 1
now_is 1800000000
# Seen with auto-merge on again, a later removal by hand is a person's.
fresh
echo "REGENERATED 65 (re-enqueued)" >"$FAKE_GH/refresh-65"
unmergeable "$ENTRY"
now_is $((NOW + 100))
world '[{"n":65,"auto":true,"contexts":'"$CI_RUNNING"'}]'
shep --once
now_is $((NOW + 100))
world "$OUTSIDE"
shep --once
check "queued again since, then taken out by hand: left alone" test "$OUT" == QUIET
check "no label" uncalled "labels"
now_is 1800000000
# A removal by hand of one never handed to pr-refresh is left alone as before.
fresh
world "$OUTSIDE"
shep --once
check "a removal by hand with no refresh before it: left alone" test "$OUT" == QUIET
NOW=1800000000

# Handed to an agent with the entry still queued: what the agent then does (a push,
# which takes it out of the queue) is not the refresh stopping half way.
fresh
echo "NEEDS-AGENT 66 conflicts with main outside the generated tables: Majik.Core/Game.cs" >"$FAKE_GH/refresh-66"
unmergeable '[{"n":66,"queue":true,"queue_state":"UNMERGEABLE","mergeable":"CONFLICTING","contexts":'"$CI_GREEN"'}]'
now_is $((NOW + 100))
world '[{"n":66,"sha":"beef","event":["REMOVED","MANUAL",60],"contexts":'"$CI_RUNNING"'}]'
shep --once
check "labelled once, its agent's push gets no second label" test "$(count_calls issues/66/comments)" == 1
check "and QUIET" test "$OUT" == QUIET
now_is 1800000000

# The pass can run long (a refresh before this one): the entry may have recovered
# or merged by the time pr-refresh reads it. That is not for an agent.
for moved in "in the merge queue" merged closed; do
    fresh
    echo "SKIPPED 67 ($moved)" >"$FAKE_GH/refresh-67"
    unmergeable '[{"n":67,"queue":true,"queue_state":"UNMERGEABLE","mergeable":"CONFLICTING","contexts":'"$CI_GREEN"'}]'
    check "moved on before pr-refresh read it ($moved): pr-refresh was asked" called "refresh --rerun-flaky 67"
    check "and no label ($moved)" uncalled "labels"
    now_is 1800000000
done

# A label of another kind for the same commit (a queue drop an agent sorted out and
# queued again) does not hide an entry that is UNMERGEABLE now.
fresh
echo "REGENERATED 68 (re-enqueued)" >"$FAKE_GH/refresh-68"
unmergeable '[{"n":68,"queue":true,"queue_state":"UNMERGEABLE","mergeable":"CONFLICTING","comments":["<!-- pr-shepherd:refresh:0000000000000000000000000000000000000068 -->"],"contexts":'"$CI_GREEN"'}]'
check "labelled for a drop earlier: an UNMERGEABLE entry is still refreshed" has "68 REFRESHED"
now_is 1800000000

# A dry run runs nothing.
fresh
world "$UNMERGEABLE"
shep --once
now_is $((NOW + 200))
world "$UNMERGEABLE"
shep --once --dry-run
check "a dry run says what it would do for an unmergeable entry" has "would run pr-refresh.sh --rerun-flaky 56"
check "and runs nothing" test ! -s "$FAKE_GH/calls"
now_is 1800000000
NOW=1800000000

# A drop whose merge_group run failed on a generated table: pr-refresh regenerates and enqueues.
fresh
world '[{"n":57,"committed":3000,"updated":3000,"event":["REMOVED","FAILED_CHECKS",300],"contexts":'"$CI_GREEN"'}]'
echo "REGENERATED 57 (re-enqueued)(rewrote Majik.Core.Tests/Zones/zone-funnel-sites.tsv)" >"$FAKE_GH/refresh-57"
shep --once
check "a drop on generated tables is handed to pr-refresh" called "refresh --rerun-flaky 57"
check "REFRESHED, no label" has "57 REFRESHED"
check "no needs-agent" uncalled "labels"
fresh
world '[{"n":58,"committed":3000,"updated":3000,"event":["REMOVED","FAILED_CHECKS",300],"contexts":'"$CI_GREEN"'}]'
echo "NEEDS-AGENT 58 failed in the merge queue: A.RealTests.Breaks" >"$FAKE_GH/refresh-58"
shep --once
check "a real merge_group failure is labelled" called "issues/58/labels -f labels[]=needs-agent"
check "with the test names in the comment" called "A.RealTests.Breaks"

# A leg ended at its time limit (#6111): the queue drops the pull request, the run's
# leg is cancelled and build-test fails. pr-refresh re-runs it and enqueues; the
# shepherd calls that a refresh, labels nothing and wakes nobody.
fresh
world '[{"n":59,"committed":3000,"updated":3000,"event":["REMOVED","FAILED_CHECKS",300],"contexts":'"$CI_GREEN"'}]'
echo "RERAN 59 (merge queue: core-tests (engine) (time limit); re-enqueued)" >"$FAKE_GH/refresh-59"
shep --once
check "a drop on a leg's time limit is handed to pr-refresh" called "refresh --rerun-flaky 59"
check "it is a REFRESHED, as a flaky drop is" has "59 REFRESHED"
check "no needs-agent" uncalled "labels"

# ---- RED ----------------------------------------------------------------------------

fresh
world '[{"n":11,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RED"'}]'
echo "NEEDS-AGENT 11 failed: Majik.X.Fails" >"$FAKE_GH/refresh-11"
shep --once
check "a failed required check names the failed checks (RED, then NEEDS-AGENT once labelled)" has "11 NEEDS-AGENT failed: bot-server-gate (gate), core-tests (engine) (auto-merge on)"
check "a failure of a check that is not required is not named" lacks "snyk"
check "pr-refresh is asked first, with --rerun-flaky" called "refresh --rerun-flaky 11"
check "it could not fix it: the label" called "issues/11/labels -f labels[]=needs-agent"
check "one comment naming the failed checks" called "failed: bot-server-gate (gate), core-tests (engine)"
check "that says auto-merge is still on" called "Auto-merge is still on"
check "and has the marker" called "<!-- pr-shepherd:red:0000000000000000000000000000000000000011 -->"
check "WAKE 11" test "${OUT##*$'\n'}" == "WAKE 11"
shep --once
check "the same commit again: reported, not asked again" has "11 RED failed:"
check "one comment still" test "$(count_calls issues/11/comments)" == 1
check "pr-refresh ran once" test "$(count_calls 'refresh --rerun-flaky 11')" == 1
check "QUIET the second time" test "${OUT##*$'\n'}" == QUIET

# A leg cancelled at its time limit, build-test red with it: a required check failed, pr-refresh
# re-runs the leg (#6111); no label, no wake.
CI_LIMIT='[["dco","COMPLETED","SUCCESS"],["core-tests (engine)","COMPLETED","CANCELLED"],["api-tests (rest)","COMPLETED","SUCCESS"],["bot-server-gate (gate)","COMPLETED","SUCCESS"],["build-test","COMPLETED","FAILURE"]]'
fresh
world '[{"n":13,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_LIMIT"'}]'
echo "RERAN 13 (core-tests (engine) (time limit); re-enqueued)" >"$FAKE_GH/refresh-13"
shep --once
check "a leg cancelled at its limit is handed to pr-refresh with --rerun-flaky" called "refresh --rerun-flaky 13"
check "its re-run is a REFRESHED" has "13 REFRESHED"
check "no label" uncalled "labels"
check "QUIET" test "${OUT##*$'\n'}" == QUIET

# A flaky failure: pr-refresh re-runs it; no label, no wake, not asked again at once.
fresh
world '[{"n":12,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RED"'}]'
echo "RERAN 12 (Majik.X.Flaky)" >"$FAKE_GH/refresh-12"
shep --once
check "a known flaky failure is REFRESHED by pr-refresh" has "12 REFRESHED"
check "no label" uncalled "labels"
check "QUIET" test "${OUT##*$'\n'}" == QUIET
now_is $((NOW + 60))
shep --once
check "a minute later it is not run again" has "12 RED failed: bot-server-gate (gate), core-tests (engine) (pr-refresh ran 60 s ago)"
now_is $((NOW + 100))
shep --once
check "nor" test "$(count_calls 'refresh --rerun-flaky 12')" == 1
now_is $((NOW + 400))
shep --once
check "after 5 minutes still red: asked again" test "$(count_calls 'refresh --rerun-flaky 12')" == 2
now_is $((NOW + 800))
shep --once
now_is $((NOW + 1200))
shep --once
check "three tries and no more" test "$(count_calls 'refresh --rerun-flaky 12')" == 3
check "then the label: still red after three tries" called "still red after pr-refresh.sh ran 3 times"
check "and WAKE" test "${OUT##*$'\n'}" == "WAKE 12"
now_is 1800000000

# A label already there: an agent has it.
fresh
world '[{"n":13,"auto":true,"labels":["needs-agent"],"committed":900,"updated":900,"contexts":'"$CI_RED"'}]'
shep --once
check "a pull request with needs-agent is the agent's" has "13 NEEDS-AGENT (labelled needs-agent"
check "nothing is run or written" test ! -s "$FAKE_GH/calls"

# ---- a needs-agent pull request whose agent went quiet (#5851) ----------------------------

# at <minutes> <spec> [args] — one pass that many minutes into the case
at() {
    local minutes=$1 spec=$2
    shift 2
    now_is $((1800000000 + minutes * 60))
    world "$spec"
    shep --once "$@"
}
last_line() { echo "${OUT##*$'\n'}"; }
last_is() { [[ $(last_line) == "$1" ]]; }
# labelled <number> [more fields] — an open pull request an agent was given
labelled() { echo '[{"n":'"$1"',"auto":true,"labels":["needs-agent"],"contexts":'"$CI_RED"${2:+,$2}'}]'; }

fresh
at 0 "$(labelled 80)"
check "the first sight of needs-agent is recorded" grep -qE '^needs:80:0+80 1800000000$' "$T/state"
check "and is no wake" last_is "QUIET"
at 44 "$(labelled 80)"
check "44 minutes without activity: not yet" last_is "QUIET"
at 46 "$(labelled 80)"
check "46 minutes: the line says why" has "80 NEEDS-AGENT needs-agent, no activity for 46 min"
check "and asks for a check of an agent that may still be at work" has "(no new commit or comment: check its agent, which may still be at work)"
check "and it wakes, with the reason" last_is "WAKE 80 (needs-agent, no activity for 46 min)"
check "exit 0" test "$CODE" == 0
check "nothing is written to GitHub and nothing refreshed" test ! -s "$FAKE_GH/calls"
check "one read a pass, no other call" test "$(cat "$FAKE_GH/graphql-count")" == 3
check "which asks if older comments were omitted" grep -qE 'comments\(last: [0-9]+\) \{ pageInfo \{ hasPreviousPage \}' "$FAKE_GH/queries"
check "and when each comment was last written" grep -qF 'nodes { id body createdAt updatedAt authorAssociation lastEditedAt isMinimized author { login } }' "$FAKE_GH/queries"
at 47 "$(labelled 80)"
check "once for each head commit" last_is "QUIET"
check "the line is the plain one again" has "80 NEEDS-AGENT (labelled needs-agent, an agent has it)"
at 600 "$(labelled 80)"
check "hours later: still once" last_is "QUIET"
at 6000 "$(labelled 80)"
at 6100 "$(labelled 80)"
check "after the state file is pruned (3 days): still once" last_is "QUIET"

# A push in time: the timer starts again with the new head commit, and it may wake once more.
fresh
at 0 "$(labelled 81)"
at 30 "$(labelled 81 '"sha":"beef"')"
at 50 "$(labelled 81 '"sha":"beef"')"
check "a push 30 minutes in: no wake at 50" last_is "QUIET"
at 76 "$(labelled 81 '"sha":"beef"')"
check "46 minutes after the push was seen: wake" last_is "WAKE 81 (needs-agent, no activity for 46 min)"
at 80 "$(labelled 81 '"sha":"cafe"')"
at 130 "$(labelled 81 '"sha":"cafe"')"
check "a new head after a wake may wake once more" last_is "WAKE 81 (needs-agent, no activity for 50 min)"

# A comment in time: the timer starts from the comment.
fresh
at 0 "$(labelled 82)"
at 50 "$(labelled 82 '"comments":[["verdict",1200]]')"
check "a comment posted 20 minutes ago: no wake at 50" last_is "QUIET"
at 76 "$(labelled 82 '"comments":[["verdict",2760]]')"
check "46 minutes after the comment: wake" last_is "WAKE 82 (needs-agent, no activity for 46 min)"
fresh
at 0 "$(labelled 82)"
at 50 "$(labelled 82 '"comments":[["progress",100000,1200]]')"
check "an edited comment is activity too" last_is "QUIET"

# The time is configurable.
fresh
at 0 "$(labelled 83)" --quiet-after 10
at 9 "$(labelled 83)" --quiet-after 10
check "--quiet-after 10: not at 9 minutes" last_is "QUIET"
at 11 "$(labelled 83)" --quiet-after 10
check "but at 11" last_is "WAKE 83 (needs-agent, no activity for 11 min)"
for bad in x 0 '' -5 1.5; do
    shep --once --quiet-after "$bad"
    check "--quiet-after '$bad' is refused" test "$CODE" == 2
done
shep --once --quiet-after
check "the flag wants a number of minutes" test "$CODE" == 2

# Longer than the 3 days other state lines are kept: each run prunes first.
fresh
at 0 "$(labelled 92)" --quiet-after 5000
at 5001 "$(labelled 92)" --quiet-after 5000
check "--quiet-after longer than 3 days still runs out" last_is "WAKE 92 (needs-agent, no activity for 5001 min)"

# Labelled by the shepherd itself: the time runs from the label, and its own comment
# does not count against the agent.
fresh
at 0 '[{"n":84,"auto":true,"contexts":[]}]'
check "labelled by this pass" last_is "WAKE 84"
check "its comment says to keep the label until the agent has finished" called "when its agent has finished"
at 46 '[{"n":84,"auto":true,"labels":["needs-agent"],"contexts":[],"comments":[["<!-- pr-shepherd:noci:x -->",2760]]}]'
check "46 minutes after its own label: wake" last_is "WAKE 84 (needs-agent, no activity for 46 min)"

# Auto-merge off (as after UNQUEUED): not watched for anything else, but timed. The
# label hold does not stop it: someone holds it, and that someone may have stopped.
OFF='[{"n":85,"labels":["needs-agent","hold"],"contexts":'"$CI_GREEN"'}]'
fresh
at 0 "$OFF"
check "auto-merge off: no line before the time is up" test "$OUT" == QUIET
at 46 "$OFF"
check "then the line" has "85 NEEDS-AGENT needs-agent, no activity for 46 min"
check "and the wake" last_is "WAKE 85 (needs-agent, no activity for 46 min)"

# A reviewer holding a PR can also go quiet without a needs-agent label.
HELD='[{"n":85,"labels":["hold"],"mergeable":"CONFLICTING","mss":"DIRTY"}]'
fresh
at 0 "$HELD" --wake-on-merge 85
check "a named held conflict belongs to its holder" has "HELD 85 conflicts with main; the holder refreshes"
at 44 "$HELD" --wake-on-merge 85
check "a held conflict is reported once per head" lacks "HELD 85"
check "44 minutes: a held PR does not wake" last_is "QUIET"
at 45 "$HELD" --wake-on-merge 85
check "45 minutes: a due wake waits for the next pass, which can see a review start" last_is "QUIET"
at 46 "$HELD" --wake-on-merge 85
check "46 minutes: a held PR wakes without a label" last_is "WAKE 85 (hold, no activity for 46 min)"
at 47 '[{"n":85,"sha":"beef","labels":["hold"],"mergeable":"UNKNOWN","mss":"DIRTY"}]' 85
check "the new conflicted head is reported" has "HELD 85 conflicts with main; the holder refreshes"
check "the new head resets the timer" last_is "QUIET"
at 92 '[{"n":85,"sha":"beef","labels":["hold"],"mergeable":"CONFLICTING","comments":[["still working",60]]}]' 85
check "a comment resets the holder timer" last_is "QUIET"
check "the holder never gets a refresh or a label" test ! -s "$FAKE_GH/calls"

# The queue has it, or it is a draft: nothing is stuck. UNMERGEABLE is.
QUEUED_AND_DRAFT='[{"n":86,"queue":true,"labels":["needs-agent"],"contexts":'"$CI_GREEN"'},{"n":87,"draft":true,"labels":["needs-agent"],"contexts":'"$CI_GREEN"'}]'
fresh
at 0 "$QUEUED_AND_DRAFT"
at 600 "$QUEUED_AND_DRAFT"
check "in the merge queue or a draft: no wake" last_is "QUIET"
STUCK_ENTRY='[{"n":88,"queue":true,"queue_state":"UNMERGEABLE","labels":["needs-agent"],"contexts":'"$CI_GREEN"'}]'
fresh
at 0 "$STUCK_ENTRY"
at 46 "$STUCK_ENTRY"
check "an UNMERGEABLE entry an agent has gone quiet on: wake" last_is "WAKE 88 (needs-agent, no activity for 46 min)"

# The label taken off and put back: the time starts again, also for one that is not
# watched without it.
fresh
at 0 "$OFF"
at 10 '[{"n":85,"contexts":'"$CI_RUNNING"'}]'
at 300 "$OFF"
check "labelled again later on the same commit: the time starts again" last_is "QUIET"
at 346 "$OFF"
check "and runs out again" last_is "WAKE 85 (needs-agent, no activity for 46 min)"

# A loop ends on it; a pass that also labels one names both.
fresh
at 0 "$(labelled 89)"
now_is $((1800000000 + 2760))
world '[{"n":89,"auto":true,"labels":["needs-agent"],"contexts":'"$CI_RED"'},{"n":90,"auto":true,"contexts":[]}]'
loop 1
check "a loop says the quiet wake and the newly labelled one as two events" events_are \
    "WAKE 89 needs-agent, no activity for 46 min|WAKE 90 CI never started for 0000000 (CI and dco missing)"
check "in one pass" test "$(cat "$FAKE_GH/graphql-count")" == 2

# A dry run says it would wake and records nothing.
fresh
at 0 "$(labelled 91)"
at 46 "$(labelled 91)" --dry-run
check "a dry run says the wake" last_is "WAKE 91 (needs-agent, no activity for 46 min)"
at 47 "$(labelled 91)"
check "and the real pass after it still wakes" last_is "WAKE 91 (needs-agent, no activity for 47 min)"
NOW=1800000000

# ---- CONFLICT and DROPPED --------------------------------------------------------------

# A conflict in an exception list (#5828) is pr-refresh.sh's: no label.
fresh
echo "REGENERATED 70 (re-enqueued)(rewrote Majik.Core.Api.Tests/DeckValidation/characteristics-not-yet.tsv)" >"$FAKE_GH/refresh-70"
world '[{"n":70,"auto":true,"mergeable":"CONFLICTING","mss":"DIRTY","committed":900,"updated":900,"contexts":[]}]'
shep --once
check "a conflict pr-refresh merged by row is REFRESHED" has "70 REFRESHED"
check "and nothing is labelled" uncalled "labels"
check "and QUIET" test "${OUT##*$'\n'}" == QUIET

fresh
world '[{"n":14,"auto":true,"mergeable":"CONFLICTING","mss":"DIRTY","committed":900,"updated":900,"contexts":[]}]'
echo "REFRESHED 14" >"$FAKE_GH/refresh-14"
shep --once
check "a conflict is handed to pr-refresh" called "refresh --rerun-flaky 14"
check "REFRESHED when it merged main" has "14 REFRESHED"
check "no label then" uncalled "labels"
fresh
world '[{"n":14,"auto":true,"mergeable":"CONFLICTING","mss":"DIRTY","committed":900,"updated":900,"contexts":[]}]'
echo "NEEDS-AGENT 14 conflicts in Majik.Core/Source.cs" >"$FAKE_GH/refresh-14"
shep --once
check "a source conflict pr-refresh cannot merge: the label" called "issues/14/labels"
check "with the reason" called "pr-refresh.sh could not bring it up to date: conflicts in Majik.Core/Source.cs"
check "WAKE 14" test "${OUT##*$'\n'}" == "WAKE 14"
fresh
world '[{"n":14,"labels":["shepherd"],"mergeable":"UNKNOWN","mss":"DIRTY","committed":900,"updated":900,"contexts":[]}]'
echo "REFRESHED 14" >"$FAKE_GH/refresh-14"
shep --once
check "mergeStateStatus DIRTY alone is a conflict" has "14 REFRESHED"

fresh
world '[{"n":14,"labels":["hold"],"mergeable":"CONFLICTING"},{"n":17,"auto":true,"labels":["hold"],"contexts":'"$CI_RED"'},{"n":18,"auto":true,"labels":["hold"],"contexts":[]},{"n":19,"labels":["hold","shepherd"],"contexts":'"$CI_GREEN"'}]'
shep --once
check "a held conflict is reported even without auto-merge or a named PR" has "HELD 14 conflicts with main; the holder refreshes"
check "held PRs also skip red, missing CI and idle actions" test ! -s "$FAKE_GH/calls"

# Dropped from the queue: auto-merge is cleared; the removal event says why.
fresh
world '[{"n":15,"event":["REMOVED","CI_FAILURE",300],"committed":9000,"updated":9000,"contexts":'"$CI_GREEN"'}]'
echo "SKIPPED 15 (up to date with main; re-enqueued)" >"$FAKE_GH/refresh-15"
shep --once
check "dropped for a failed check and not queued again: pr-refresh" called "refresh --rerun-flaky 15"
check "REFRESHED when it re-enqueued" has "15 REFRESHED"
check "no label" uncalled "labels"
fresh
world '[{"n":15,"event":["REMOVED","CI_FAILURE",20],"committed":9000,"updated":9000,"contexts":'"$CI_GREEN"'}]'
shep --once
check "a queue entry that cleared 20 s ago is rechecked, not called a drop" has "15 WAITING (left the queue 20 s ago"
check "pr-refresh is not run" uncalled "refresh"
fresh
world '[{"n":15,"event":["REMOVED","MANUAL",300],"committed":9000,"updated":9000,"contexts":'"$CI_GREEN"'}]'
shep --once
check "taken out by a person: left alone" test "$OUT" == QUIET
fresh
world '[{"n":15,"event":["REMOVED","CI_FAILURE",90000],"committed":9000,"updated":9000,"contexts":'"$CI_GREEN"'}]'
shep --once
check "a drop more than 6 hours old: left alone" test "$OUT" == QUIET
fresh
world '[{"n":15,"event":["REMOVED","MERGE_CONFLICT",300],"committed":9000,"updated":9000,"contexts":'"$CI_GREEN"'}]'
echo "NEEDS-AGENT 15 failed in the merge queue: Majik.X.Y" >"$FAKE_GH/refresh-15"
shep --once
check "dropped and pr-refresh answers NEEDS-AGENT: the label" called "issues/15/labels"
check "with its reason" called "failed in the merge queue: Majik.X.Y"
fresh
world '[{"n":15,"event":["REMOVED","CI_TIMEOUT",300],"committed":9000,"updated":9000,"contexts":'"$CI_GREEN"'}]'
echo "REFRESHED 15 (re-enqueue failed, see /x)" >"$FAKE_GH/refresh-15"
shep --once
check "pr-refresh could not re-enqueue: the label" called "issues/15/labels"

# ---- who is looked at -------------------------------------------------------------------

fresh
world '[{"n":16,"draft":true,"auto":true,"contexts":'"$CI_RED"'},{"n":17,"queue":true,"contexts":'"$CI_GREEN"'}]'
shep --once
check "a draft is not watched" lacks "16 "
check "the others are" has "17 MERGING"
fresh
world '[{"n":18,"auto":true,"contexts":'"$CI_RUNNING"',"committed":900,"updated":900},{"n":19,"auto":true,"contexts":'"$CI_RUNNING"',"committed":900,"updated":900}]'
shep --once 19
check "named pull requests limit the pass" lacks "18 "
check "the one named is read" has "19 WAITING"
shep --once 20
check "a number that is not open is GONE (merged or closed)" has "20 GONE (not open)"

# ---- dry run --------------------------------------------------------------------------------

fresh
world '[{"n":21,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RED"'},{"n":22,"auto":true,"mergeable":"CONFLICTING","committed":900,"updated":900,"contexts":[]},{"n":23,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
shep --once --dry-run
check "a dry run says what it would do for a red pull request" has "would run pr-refresh.sh --rerun-flaky 21"
check "for a conflict" has "22 CONFLICT"
check "for CI that never started" has "would label needs-agent and comment: CI never started"
check "writes nothing" test ! -s "$FAKE_GH/calls"
check "and records nothing" test ! -e "$T/state"
check "it prints a wake line" test "${OUT##*$'\n'}" == "WAKE 23"

# ---- wake on merge (#5753) ------------------------------------------------------------------

# looked <number> <state> ... — what the lookup of the named pull requests answers
# (a state of "-" is a pull request GitHub does not know: null).
looked() {
    local fields='' state
    while (($#)); do
        if [[ $2 == - ]]; then state=null; else state="{\"state\":\"$2\"}"; fi
        fields+="${fields:+,}\"p$1\":$state"
        shift 2
    done
    echo "{\"data\":{\"repository\":{$fields}}}" >"$FAKE_GH/lookup.json"
}
lookups() { cat "$FAKE_GH/lookup-count" 2>/dev/null || echo 0; }
# the waits between passes and on a rate limit (a label also sleeps 1 s after each write)
waits() { grep -vx 1 "$FAKE_GH/sleeps" 2>/dev/null | paste -sd' ' -; }
asked() { grep -qF -- "$1" "$FAKE_GH/lookup-queries" 2>/dev/null; }
unasked() { ! asked "$1"; }

fresh
world '[]'
looked 20 MERGED
shep --once --wake-on-merge 20
check "a named pull request that merged is MERGED" has "20 MERGED (merged)"
check "and ends with DONE" last_is "DONE merged=20 closed=-"
check "exit 0" test "$CODE" == 0
check "one lookup call" test "$(lookups)" == 1
check "asking for that number" asked "p20: pullRequest(number: 20)"
check "nothing written" test ! -s "$FAKE_GH/calls"

fresh
world '[]'
looked 20 CLOSED
shep --once --wake-on-merge '#20'
check "closed without merge is CLOSED" has "20 CLOSED (closed without merge)"
check "DONE names it as closed" last_is "DONE merged=- closed=20"

# Dropped from the queue (refreshed, the loop goes on), then merged.
fresh
world '[{"n":30,"event":["REMOVED","CI_FAILURE",300],"committed":9000,"updated":9000,"contexts":'"$CI_GREEN"'}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[]'
echo "SKIPPED 30 (up to date with main; re-enqueued)" >"$FAKE_GH/refresh-30"
looked 30 MERGED
loop 2 --wake-on-merge 30
check "a dropped named pull request is refreshed" has "30 REFRESHED"
check "once" test "$(count_calls 'refresh --rerun-flaky 30')" == 1
check "and the loop goes on until it merged" test "$(cat "$FAKE_GH/graphql-count")" == 2
check "waiting the interval" test "$(waits)" == "90 90"
check "the merge is an event" events_are "MERGED 30"

# The #5707 shape: green checks, auto-merge on, and a conflict with main.
CONFLICTED='[{"n":40,"auto":true,"mergeable":"CONFLICTING","mss":"DIRTY","committed":9000,"updated":9000,"contexts":'"$CI_GREEN"'}]'
fresh
world "$CONFLICTED"
echo "REFRESHED 40" >"$FAKE_GH/refresh-40"
shep --once
check "green, auto-merge on, in conflict: refreshed (#5707)" has "40 REFRESHED"
fresh
world "$CONFLICTED"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[]'
echo "REFRESHED 40" >"$FAKE_GH/refresh-40"
looked 40 MERGED
loop 2 --wake-on-merge 40
check "named and in conflict: refreshed (#5707)" called "refresh --rerun-flaky 40"
check "REFRESHED, not a wake" has "40 REFRESHED"
check "no label" uncalled "labels"
check "the loop goes on to the merge" test "$(cat "$FAKE_GH/graphql-count")" == 2
check "the only event is the merge" events_are "MERGED 40"

# A held conflict is reported once for each head, including consecutive heads
# whose report would otherwise look identical to the loop.
fresh
world '[{"n":40,"labels":["hold"],"mergeable":"CONFLICTING"}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
world '[{"n":40,"sha":"beef","labels":["hold"],"mergeable":"CONFLICTING"}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/3"
world '[]'
looked 40 CLOSED
loop 4 --wake-on-merge 40
check "the loop reports each held conflict head once" test "$(grep -c ' HELD 40 conflicts with main; the holder refreshes (head ' <<<"$OUT")" == 2
check "held heads perform no actions before the PR closes" test ! -s "$FAKE_GH/calls"
check "a held named PR still reports that it closed" events_are \
    "HELD 40 conflicts with main; the holder refreshes (head 0000000, notify its reviewer now)|HELD 40 conflicts with main; the holder refreshes (head beef, notify its reviewer now)|CLOSED 40"

# A dry run records nothing; its loop still says it once for each head.
rm -rf "$FAKE_GH/graphql-count" "$T/state" "$T/dir"
loop 4 --dry-run --wake-on-merge 40
check "a dry loop too reports each held conflict head once" test "$(grep -c ' HELD 40 conflicts with main; the holder refreshes (head ' <<<"$OUT")" == 2
check "a dry loop prints the event, once" test "$(grep -c ' CLOSED 40$' <<<"$OUT")" == 1
check "and writes no events, state or pid file" test ! -e "$T/dir/events" -a ! -e "$T/state" -a ! -e "$T/dir/pid"

# An ordinary refresh reports a refused push as SKIPPED. A later poll sees the
# reviewer's new, mergeable head. Neither poll labels the pull request.
fresh
world "$CONFLICTED"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[{"n":40,"sha":"beef","auto":true,"mergeable":"MERGEABLE","mss":"CLEAN","committed":30,"updated":30,"contexts":'"$CI_RUNNING"'}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
world '[]'
looked 40 MERGED
echo "SKIPPED 40 (push rejected (did the branch move?), see /x)" >"$FAKE_GH/refresh-40"
loop 3 --wake-on-merge 40
check "a rejected refresh is visible" has "push rejected"
check "a rejected push is followed by the normal poll" has "40 WAITING (30 s since the push"
check "one read per poll and the usual interval" test "$(cat "$FAKE_GH/graphql-count") $(waits)" == "3 90 90 90"
check "only the eventual merge requires a lookup" test "$(lookups)" == 1
check "the resolved conflict has no label or comment" uncalled "issues/40/"
check "the merge is the only event: no wake for a stale conflict" events_are "MERGED 40"

# The queue refresh may already have dequeued the PR when its push is refused.
QUEUE_CONFLICT='[{"n":40,"queue":true,"queue_state":"UNMERGEABLE","mergeable":"CONFLICTING","mss":"DIRTY"}]'
for status in UNKNOWN MERGEABLE CONFLICTING; do
    fresh
    now_is 1800000000
    echo "NEEDS-AGENT 40 taken out of the merge queue, then: push rejected (did the branch move?), see /x" >"$FAKE_GH/refresh-40"
    unmergeable "$QUEUE_CONFLICT"
    check "a rejected queue refresh waits for a fresh PR state ($status)" last_is "QUIET"
    now_is $((NOW + 90))
    world '[{"n":40,"mergeable":"'"$status"'","event":["REMOVED","MANUAL",90]}]'
    shep --once
    if [[ $status == CONFLICTING ]]; then
        check "a still-conflicting dequeued PR needs an agent" last_is "WAKE 40"
    else
        check "a dequeued PR with $status mergeability gets no stale label" uncalled "issues/40/"
    fi
    check "queue rejection adds no API read" test "$(cat "$FAKE_GH/graphql-count") $(lookups)" == "3 0"
    [[ $status != CONFLICTING ]] || continue
    # Nobody queues it again: it must not be forgotten.
    now_is $((NOW + 1200))
    world '[{"n":40,"mergeable":"'"$status"'","event":["REMOVED","MANUAL",1290]}]'
    shep --once
    check "still out of the queue 20 minutes later ($status): an agent" last_is "WAKE 40"
done

# Queued again by whoever beat our push: the episode is over, and a later removal
# by a person is left alone.
fresh
now_is 1800000000
echo "NEEDS-AGENT 40 taken out of the merge queue, then: push rejected (did the branch move?), see /x" >"$FAKE_GH/refresh-40"
unmergeable "$QUEUE_CONFLICT"
now_is $((NOW + 90))
world '[{"n":40,"auto":true,"contexts":'"$CI_RUNNING"'}]'
shep --once
now_is $((NOW + 1800))
world '[{"n":40,"event":["REMOVED","MANUAL",60]}]'
shep --once
check "queued again, later taken out by a person: left alone" uncalled "issues/40/"
now_is 1800000000

# Green, auto-merge on, never queued: refreshed, not a wake.
fresh
world '[{"n":40,"auto":true,"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
echo "SKIPPED 40 (up to date with main; re-enqueued)" >"$FAKE_GH/refresh-40"
shep --once --wake-on-merge 40
check "a stuck named pull request is refreshed as today" has "40 REFRESHED"
check "and QUIET" last_is "QUIET"
check "no lookup while it is open" test "$(lookups)" == 0

fresh
world '[{"n":41,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RED"'}]'
echo "NEEDS-AGENT 41 failed: x" >"$FAKE_GH/refresh-41"
loop 1 --wake-on-merge 41
check "a named pull request that needs an agent still wakes" events_are "WAKE 41 a required check failed: bot-server-gate (gate), core-tests (engine); pr-refresh.sh: failed: x"

fresh
world '[{"n":43,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
looked 42 MERGED
loop 1 --wake-on-merge 42
check "a merge and a new label in one pass: two events" events_are "MERGED 42|WAKE 43 CI never started for 0000000 (CI and dco missing)"

fresh
world '[{"n":44,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RUNNING"'}]'
looked 45 MERGED
shep --once --wake-on-merge 44,45
check "several named: the open one is read" has "44 WAITING (running:"
check "the merged one is named" last_is "DONE merged=45 closed=-"
check "one lookup call" test "$(lookups)" == 1
check "for the absent one" asked "p45:"
check "and not the open one" unasked "p44:"

fresh
world '[]'
looked 44 MERGED 45 CLOSED 46 MERGED
shep --once --wake-on-merge 46,44 --wake-on-merge 45 --wake-on-merge 044
check "the flag repeats; all absent ones go in one lookup call" test "$(lookups)" == 1
check "each is listed once, in order" last_is "DONE merged=44,46 closed=45"

# A named pull request can reopen after the open-list read.
fresh
world '[]'
looked 48 OPEN
cp "$FAKE_GH/lookup.json" "$FAKE_GH/lookup-seq/1"
looked 48 OPEN
cp "$FAKE_GH/lookup.json" "$FAKE_GH/lookup-seq/2"
looked 48 MERGED
loop 3 --wake-on-merge 48
check "open but not read: WAITING, once" test "$(grep -cF '48 WAITING (opened during the poll; checking again next pass)' <<<"$OUT")" == 1
check "the loop goes on" test "$(cat "$FAKE_GH/graphql-count")" == 3
check "with one lookup a pass" test "$(lookups)" == 3
check "until it merged" events_are "MERGED 48"

# A number GitHub does not know: null, and gh exits non-zero with a NOT_FOUND error.
NOT_FOUND='"errors":[{"type":"NOT_FOUND","message":"Could not resolve to a PullRequest with the number of 49."}]'
fresh
world '[]'
echo '{"data":{"repository":{"p49":null}},'"$NOT_FOUND"'}' >"$FAKE_GH/lookup.json"
echo 1 >"$FAKE_GH/lookup-exit"
shep --once --wake-on-merge 49
check "an unknown number is GONE, not merged" has "49 GONE (not found)"
check "and ends nothing" last_is "QUIET"
check "exit 0" test "$CODE" == 0
fresh
world '[]'
echo '{"data":{"repository":{"p49":null,"p50":{"state":"MERGED"}}},'"$NOT_FOUND"'}' >"$FAKE_GH/lookup.json"
echo 1 >"$FAKE_GH/lookup-exit"
shep --once --wake-on-merge 49,50
check "an unknown number does not hide one that merged" last_is "DONE merged=50 closed=-"

# The calls of a loop with a named pull request that stays open.
fresh
world '[{"n":24,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RUNNING"'}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
world '[{"n":24,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RUNNING"'},{"n":25,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/3"
loop 3 --wake-on-merge 24
check "call budget: one read a pass" test "$(cat "$FAKE_GH/graphql-count")" == 3
check "no lookup while the named one is open" test "$(lookups)" == 0
check "90 s between passes" test "$(waits)" == "90 90 90"

# A refusal on the lookup pauses the shepherd like one on the read; nothing is
# written by the pass that hit it: a label there would never reach WAKE.
fresh
world '[{"n":43,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
echo "ERROR gh: GraphQL: You have exceeded a secondary rate limit" >"$FAKE_GH/lookup-seq/1"
echo "ERROR gh: GraphQL: You have exceeded a secondary rate limit" >"$FAKE_GH/lookup-seq/2"
looked 42 MERGED
loop 1 --wake-on-merge 42
check "a refusal on the lookup pauses the loop (stopped during the wait)" test "$CODE" == 130
check "only one lookup, and the wait respects the poll interval" test "$(lookups) $(waits)" == "1 90"
check "it says it paused" events_are "PAUSED GitHub refused graphql (short refusal); next read at $(date -u -d "@$((NOW + 90))" +%Y-%m-%dT%H:%M:%SZ)"
check "nothing was labelled" uncalled "issues/43/"
fresh
world '[]'
echo "ERROR gh: GraphQL: You have exceeded a secondary rate limit" >"$FAKE_GH/lookup.json"
shep --once --wake-on-merge 42
check "--once on a rate-limited lookup exits 3" test "$CODE" == 3
check "with no DONE" lacks "DONE"
fresh
world '[]'
echo '{"errors":[{"message":"boom"}]}' >"$FAKE_GH/lookup.json"
echo 1 >"$FAKE_GH/lookup-exit"
loop 5 --wake-on-merge 42
check "a lookup that keeps failing does not end the loop" test "$(lookups)" == 5
check "it is one ERROR event" test "$(event_count ERROR)" == 1
check "(the message is shown)" grep -q boom "$T/dir/events"
check "and is never read as merged" test "$(event_count MERGED)" == 0

fresh
world '[{"n":46,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RUNNING"'},{"n":47,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
loop 1 --wake-on-merge 46
check "the flag does not limit the pass" has "47 NO-CI"
check "and the unnamed one wakes" events_are "WAKE 47 CI never started for 0000000 (CI and dco missing)"
check "the named one is read" has "46 WAITING"

fresh
world '[]'
looked 20 MERGED
shep --once 20 --wake-on-merge 20
check "named both ways: still MERGED" last_is "DONE merged=20 closed=-"
fresh
world '[{"n":18,"auto":true,"contexts":'"$CI_RUNNING"',"committed":900,"updated":900},{"n":19,"auto":true,"contexts":'"$CI_RUNNING"',"committed":900,"updated":900},{"n":21,"auto":true,"contexts":'"$CI_RUNNING"',"committed":900,"updated":900}]'
shep --once 19 --wake-on-merge 21
check "a positional list still limits the pass" lacks "18 "
check "to itself" has "19 WAITING"
check "and the named ones" has "21 WAITING"

fresh
world '[]'
looked 20 MERGED
shep --once --dry-run --wake-on-merge 20
check "a dry run says DONE too" last_is "DONE merged=20 closed=-"
check "and writes nothing" test ! -s "$FAKE_GH/calls"

fresh
world '[{"n":54,"draft":true,"committed":3000,"updated":3000,"contexts":'"$CI_GREEN"'}]'
shep --once --wake-on-merge 54
check "a named green draft is reported like any other" has "54 READY draft is green"
world '[{"n":54,"draft":true,"committed":3000,"updated":3000,"contexts":'"$CI_RUNNING"'}]'
shep --once --wake-on-merge 54
check "a named draft is watched" has "54 WAITING (draft)"

# Naming a pull request takes nothing away from it: green, auto-merge off and never
# queued is still reported (#173), or a session would wait for a merge nobody asked for.
fresh
world '[{"n":50,"comments":["<!-- review:start --> Review started."],"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
loop 1 --wake-on-merge 50
check "a named pull request nobody queued is still UNQUEUED" has "50 UNQUEUED green for 25 min"
check "and wakes" test "$(event_count 'WAKE 50 ')" == 1
fresh
world '[{"n":50,"comments":["<!-- review:start --> Review started."],"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
shep --once 50 --wake-on-merge 50
check "also when it is named positionally too" has "50 UNQUEUED green for 25 min"
check "and that wakes" last_is "WAKE 50"
fresh
world '[{"n":51,"comments":["<!-- review:start --> Review started."],"committed":600,"updated":600,"contexts":'"$CI_GREEN"'},{"n":52,"labels":["hold"],"comments":["<!-- review:start --> Review started."],"committed":3000,"updated":3000,"contexts":'"$CI_GREEN"'}]'
shep --once --wake-on-merge 51,52
check "not before 20 minutes" has "51 OK (green; auto-merge off)"
check "the held PR is left to its holder" lacks "52 "
check "nothing written" test ! -s "$FAKE_GH/calls"

fresh
shep --once --wake-on-merge
check "the flag wants a number" test "$CODE" == 2
for bad in x '1,,2' '1,' ',1' '' '1 2'; do
    shep --once --wake-on-merge "$bad"
    check "--wake-on-merge '$bad' is refused" test "$CODE" == 2
done
check "and nothing was read" test ! -e "$FAKE_GH/graphql-count"

# ---- loop, rate limit, errors ------------------------------------------------------------------

fresh
world '[{"n":24,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RUNNING"'}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
world '[{"n":24,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_NO_BUILD_TEST"'},{"n":25,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/3"
loop 4 --interval 120
check "a loop goes on after a wake, until it is stopped (exit 130)" test "$CODE" == 130
check "four passes" test "$(cat "$FAKE_GH/graphql-count")" == 4
check "the wake is one event, not one a pass" events_are "WAKE 25 CI never started for 0000000 (CI and dco missing)"
check "an event line starts with the UTC time" grep -qE '^2027-01-15T[0-9:]{8}Z WAKE 25 ' "$T/dir/events"
check "the last line says the loop ended" grep -qE ' STOPPED \(exit 130\)$' <(tail -1 "$T/dir/events")
check "an unchanged line is not printed again" test "$(grep -c '^24 WAITING (running' <<<"$OUT")" == 1
check "it waits the interval between passes" test "$(grep -c '^120$' "$FAKE_GH/sleeps")" == 4
check "the pid file is gone" test ! -e "$T/dir/pid"

fresh
echo "ERROR gh: GraphQL: You have exceeded a secondary rate limit" >"$FAKE_GH/seq/1"
echo "ERROR gh: GraphQL: You have exceeded a secondary rate limit" >"$FAKE_GH/seq/2"
world '[{"n":26,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
loop 1
check "a refusal pauses the loop (stopped during the wait) without another poll" test "$CODE $(cat "$FAKE_GH/graphql-count")" == "130 1"
check "no attempt to handle a PR after the refusal" lacks "26 NO-CI"
check "it is one PAUSED event and no ERROR" test "$(event_count PAUSED) $(event_count ERROR)" == "1 0"

fresh
echo "ERROR gh: GraphQL: You have exceeded a secondary rate limit" >"$FAKE_GH/seq/1"
shep --once
check "--once on a rate limit exits 3" test "$CODE" == 3

fresh
echo '{"errors":[{"message":"API rate limit exceeded"}]}' >"$FAKE_GH/graphql.json"
shep --once
check "an answer that is only a rate-limit error exits 3 as a rate limit" test "$CODE" == 3
check "without waiting or retrying" test "$(cat "$FAKE_GH/graphql-count")" == 1
fresh
echo '{"errors":[{"message":"boom"}]}' >"$FAKE_GH/graphql.json"
shep --once
check "an answer that is only an error exits 3 and says what" test "$CODE" == 3
check "(the message is shown)" grep -q boom "$T/stderr"

fresh
for n in 1 2 3 4; do echo "ERROR gh: HTTP 502 Bad Gateway" >"$FAKE_GH/seq/$n"; done
world '[]'
loop 6
check "failed reads do not end a loop" test "$(cat "$FAKE_GH/graphql-count")" == 6
check "it waits the interval between them" test "$(waits)" == "90 90 90 90 90 90"
check "one ERROR at the third failure, and OK when it reads again" events_are \
    "ERROR could not read the pull requests 3 times; still trying: gh: HTTP 502 Bad Gateway |OK the pull requests are read again"
fresh
echo "ERROR gh: HTTP 502 Bad Gateway" >"$FAKE_GH/seq/1"
shep --once
check "--once still exits 3 on a failed read" test "$CODE" == 3

fresh
shep --loop --interval 30
check "an interval under 90 s is refused" test "$CODE" == 2
fresh
shep --bogus
check "so is an unknown option" test "$CODE" == 2

# ---- the wake-on-merge file (#5975) -------------------------------------------------------------

# wake_file <text with backslash escapes> — what the session wrote
wake_file() { mkdir -p "$T/dir"; printf '%b' "$1" >"$T/dir/wake-on-merge"; }

# Edited while the loop runs: added after the first pass, another after the second.
fresh
now_is 1800000000
world '[]'
looked 30 MERGED 31 CLOSED
echo "echo 30 >>'$T/dir/wake-on-merge'" >"$FAKE_GH/on-sleep/1"
echo "echo 31 >>'$T/dir/wake-on-merge'" >"$FAKE_GH/on-sleep/2"
loop 4
check "a number added to the file is reported without a restart" events_are "MERGED 30|CLOSED 31"
check "each is looked up once: after it is reported, no more" test "$(lookups)" == 2
check "the second lookup asks for the new one only" test "$(grep -c 'p30:' "$FAKE_GH/lookup-queries")" == 1
loop 2
check "a restart does not report them again" events_are "MERGED 30|CLOSED 31"
check "nor look them up" test "$(lookups)" == 2

# Old merges at the start of a watch are accounted for without replaying them.
fresh
wake_file '30 31\n'
world '[]'
echo '{"data":{"repository":{"p30":{"state":"MERGED","closedAt":"2026-01-01T00:00:00Z"},"p31":{"state":"CLOSED","closedAt":"2027-02-01T00:00:00Z"}}}}' >"$FAKE_GH/lookup.json"
loop 2
check "only the PR closed after the watch began is reported" events_are "CLOSED 31"
check "the closed PRs do not cost another read" test "$(lookups)" == 1

fresh
wake_file '49 junk\n'
world '[]'
echo '{"data":{"repository":{"p49":null}},'"$NOT_FOUND"'}' >"$FAKE_GH/lookup.json"
echo 1 >"$FAKE_GH/lookup-exit"
loop 1
loop 1
check "a restart does not repeat the invalid-list diagnostics" test "$(event_count ERROR) $(event_count GONE)" == "1 1"

# Rotation keeps a whole previous file and leaves the new event in events.
fresh
world '[{"n":30,"draft":true,"contexts":'"$CI_GREEN"'}]'
mkdir -p "$T/dir"
head -c 1048576 /dev/zero | tr '\0' x >"$T/dir/events"
printf '\n' >>"$T/dir/events"
loop 1
check "one previous events file is kept" test -f "$T/dir/events.1"
check "the new events file contains complete lines" events_are "READY 30 draft is green: ready for review (0000000); $UNSAID"

# Removed from the file: not looked at any more.
fresh
wake_file '33\n'
world '[]'
looked 33 OPEN
echo ": >'$T/dir/wake-on-merge'" >"$FAKE_GH/on-sleep/1"
loop 3
check "a number taken out of the file is dropped" test "$(lookups)" == 1

# The forms a person or a shell writes.
fresh
wake_file '\xef\xbb\xbf11, #12\r\n\n# merged later: 99\n13 14  # and 98\n#15\nabc\n'
world '[]'
looked 11 MERGED 12 MERGED 13 MERGED 14 MERGED 15 MERGED
loop 2
check "commas, lines, '#', comments, CRLF and a BOM are read; a bad word is one ERROR" events_are \
    "ERROR wake-on-merge: not a pull request number: abc|MERGED 11|MERGED 12|MERGED 13|MERGED 14|MERGED 15"

# A file number is watched like a --wake-on-merge one.
fresh
wake_file '40\n'
world "$CONFLICTED"
echo "REFRESHED 40" >"$FAKE_GH/refresh-40"
loop 1
check "a conflict on a number from the file is refreshed" called "refresh --rerun-flaky 40"

fresh
wake_file '49\n'
world '[]'
echo '{"data":{"repository":{"p49":null}},'"$NOT_FOUND"'}' >"$FAKE_GH/lookup.json"
echo 1 >"$FAKE_GH/lookup-exit"
loop 3
check "an unknown number is said once" events_are "GONE 49 not found: check the wake-on-merge list"

fresh
wake_file '30\n'
world '[]'
looked 30 MERGED
shep --once
check "--once does not read the file" test "$OUT" == QUIET

# Closed, opened again, merged: two events.
fresh
wake_file '34\n'
world '[]'
looked 34 CLOSED
world '[{"n":34,"auto":true,"contexts":'"$CI_RUNNING"',"committed":900,"updated":900}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
world '[]'
cat >"$FAKE_GH/on-sleep/2" <<'EOF'
echo '{"data":{"repository":{"p34":{"state":"MERGED"}}}}' >"$FAKE_GH/lookup.json"
EOF
loop 3
check "reopened and merged is reported after closed" events_are "CLOSED 34|MERGED 34"

# ---- held pull requests are tracked (#5975) -------------------------------------------------------

HELD60='[{"n":60,"labels":["hold"],"comments":["<!-- review:start --> Review started."],"contexts":'"$CI_GREEN"'}]'
fresh
world "$HELD60"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[]'
looked 60 MERGED
loop 3
check "a held pull request is reported when it merges, unasked" events_are "MERGED 60"
check "once" test "$(lookups)" == 1

# Seen held by one loop, gone when the next starts.
fresh
world "$HELD60"
loop 1
world '[]'
looked 60 CLOSED
loop 1
check "tracking outlives a restart" events_are "CLOSED 60"

# The reviewer removes hold and leaves auto-merge off: still tracked, not acted on
# as a named one would be (a red one with auto-merge off is nobody's).
fresh
world "$HELD60"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[{"n":60,"committed":900,"updated":900,"contexts":'"$CI_RED"'}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
world '[]'
looked 60 MERGED
loop 3
check "hold removed: no refresh for a pull request only tracked" uncalled "refresh "
check "no label either" uncalled "labels"
check "and its merge is reported" events_are "MERGED 60"

fresh
world '[{"n":60,"labels":["hold"]},{"n":61,"labels":["hold"]}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[]'
looked 60 MERGED 61 MERGED
loop 2 60
check "a positional list limits what is tracked" events_are "MERGED 60"

fresh
world "$HELD60"
shep --once
world '[]'
shep --once
check "--once tracks nothing" test "$OUT" == QUIET
check "and looks nothing up" test "$(lookups)" == 0

# The state file keeps what is tracked and reported past its 3 days.
fresh
printf 'track:70 1\nover:71 1\nopen:72 1\ntry:red:73:x 1\n' >"$T/state"
world '[]'
looked 70 OPEN
shep --once
check "track, over and open lines are not pruned" test "$(grep -cE '^(track|over|open):' "$T/state")" == 3
check "a try is" test "$(grep -c '^try:' "$T/state")" == 0

fresh
world '[{"n":43,"auto":true,"committed":900,"updated":900,"contexts":[]},{"n":44,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
echo 'repos/Majik-Gaming/majik/issues/43/labels' >"$FAKE_GH/limit-path"
loop 1
check "a refused label write pauses the loop" test "$CODE $(event_count PAUSED)" == "130 1"
check "the refusal prevents further writes on the pass" uncalled "issues/44/"

fresh
world "$CONFLICTED"
printf '%s\n' 'gh: API rate limit exceeded for user ID 1. (HTTP 403)' >"$FAKE_GH/refresh-error"
loop 1
check "a refresh refusal pauses the watcher" test "$CODE $(count_calls 'refresh --rerun-flaky 40') $(event_count PAUSED)" == "130 1 1"
check "the refresh rate limit does not label the PR" uncalled "issues/40/labels"

# ---- one loop for a directory, stop and restart (#5975) --------------------------------------------

# Give each background command its own process group so a failed test can
# tear down just its own loops, including their sleep and lock processes.
background() {
    # If interrupted between fork and registration, let cleanup see the
    # new process group before acting on the signal.
    local interrupted=0
    trap 'interrupted=1' INT TERM
    set -m
    "$@" &
    LOOP_PID=$!
    set +m
    running[$LOOP_PID]="$*"
    trap 'exit 130' INT TERM
    ((interrupted == 0)) || exit 130
}
# A loop in the background with the real 90 s wait, which a signal ends.
start_loop() { # start_loop <log> <args>
    local log=$1
    shift
    SHEPHERD_NOW=$NOW SHEPHERD_SLEEP='' background bash "$here/pr-shepherd.sh" "$@" >"$log" 2>&1
}
# A missing prerequisite ends the test here. In particular, never send
# --stop until the new loop has actually taken over the directory.
until_ok() {
    local what=$1 deadline=$((SECONDS + 30))
    shift
    until "$@" >/dev/null 2>&1; do
        ((SECONDS < deadline)) || timed_out "$what"
        sleep 0.2
    done
    echo "ok   $what"
}
pid_is() { [[ $(cat "$T/dir/pid" 2>/dev/null) == "$1" ]]; }
marked() { [[ $(wc -l <"$T/dir/refreshing/$1") -eq 6 ]]; }   # the whole marker is written
reap() {
    local deadline=$((SECONDS + 30))
    while kill -0 "$1" 2>/dev/null; do
        ((SECONDS < deadline)) || timed_out "${running[$1]} (pid $1) to exit"
        sleep 0.1
    done
    wait "$1" 2>/dev/null
    CODE=$?
    unset 'running[$1]'
}

fresh
world '[]'
start_loop "$T/loop1" --loop
first=$LOOP_PID
until_ok "a loop writes its pid" pid_is "$first"
shep --loop
check "a second loop on the same directory is refused" test "$CODE" == 4
check "and leaves the first one's pid file" pid_is "$first"
shep --once --dir "$T/other"
check "another state directory cannot start a writer for the same repository" test "$CODE" == 4
began=$SECONDS
shep --stop
check "--stop succeeds" test "$CODE" == 0
reap "$first"
check "the loop ends with 130" test "$CODE" == 130
check "without waiting out the 90 s" test $((SECONDS - began)) -lt 60
check "it says STOPPED" test "$(event_count 'STOPPED (exit 130)')" == 1
check "and removes its pid file" test ! -e "$T/dir/pid"
shep --stop
check "--stop with no loop says so" grep -q "no loop is running" "$T/stderr"

restart() {
    local first second
    fresh
    world '[]'
    start_loop "$T/loop1" --loop
    first=$LOOP_PID
    until_ok "the original loop owns the directory" pid_is "$first"
    start_loop "$T/loop2" --restart
    second=$LOOP_PID
    until_ok "--restart takes over" pid_is "$second"
    reap "$first"
    check "the old loop has ended" test "$CODE" == 130
    shep --stop
    reap "$second"
    check "the replacement loop has ended" test "$CODE" == 130
}
restart

# A process id is used again (#6178 follow-up): DIR/pid may name a process that does not
# own DIR, and only the owner is signalled. The stand-ins are loops and sleeps of this run.
stranger() { # stranger <name> — a process of that name, its id in STRANGER
    # shellcheck disable=SC2016  # the child bash expands its own argument
    background bash -c 'exec -a "$1" sleep 300' stranger "$1"
    STRANGER=$LOOP_PID
    until_ok "a process named $1 runs" grep -qa "^$1" "/proc/$STRANGER/cmdline"
}
ends() { kill "$1" 2>/dev/null; reap "$1"; }
for name in sleep pr-shepherd-follower; do
    fresh
    world '[]'
    mkdir -p "$T/dir"
    stranger "$name"
    echo "$STRANGER" >"$T/dir/pid"
    shep --stop
    check "--stop with the reused id of $name finds no loop" grep -q "no loop is running" "$T/stderr"
    check "and leaves $name running" kill -0 "$STRANGER"
    : >"$T/dir/lock"   # as a loop that was killed leaves it
    loop 1 --restart
    check "--restart takes the directory of a loop that was killed" test "$CODE $(cat "$FAKE_GH/graphql-count")" == "130 1"
    check "and leaves $name running" kill -0 "$STRANGER"
    ends "$STRANGER"
done

# The loop of another directory is no owner of this one; with this one locked and its
# owner not the process recorded, nothing is signalled at all.
fresh
world '[]'
mkdir -p "$T/other tmp" "$T/dir"
rm -rf "$T/apart"
cd "$T" || exit 1
TMPDIR="$T/other tmp" SHEPHERD_STATE="$T/apart/state" start_loop "$T/loop2" --loop --dir apart
other=$LOOP_PID
cd "$repo" || exit 1
until_ok "a loop of another directory, named relatively, runs" grep -qx "$other" "$T/apart/pid"
echo "$other" >"$T/dir/pid"
shep --stop
check "--stop does not stop the loop of another directory" test "$CODE" == 0
check "which runs on" kill -0 "$other"
start_loop "$T/loop1" --loop
first=$LOOP_PID
until_ok "a loop owns this directory" pid_is "$first"
echo "$other" >"$T/dir/pid"
SHEPHERD_OWNER_TRIES=2 shep --stop   # each try costs seconds on a busy machine
check "--stop cannot verify the owner of a locked directory and exits 4" test "$CODE" == 4
check "and says that nothing was signalled" grep -q "nothing was signalled" "$T/stderr"
check "the owner runs on" kill -0 "$first"
check "and so does the other loop" kill -0 "$other"
echo "$first" >"$T/dir/pid"
shep --stop
reap "$first"
check "the owner is stopped once it is recorded again" test "$CODE" == 130
shep --stop --dir "$T/apart"
reap "$other"
check "and the other loop through its own directory" test "$CODE" == 130

# A lock that cannot be probed is not taken for a free one.
fresh
mkdir -p "$T/dir/lock"   # python cannot open a directory
shep --stop
check "--stop with a lock it cannot probe exits 4" test "$CODE" == 4
check "and does not say that no loop runs" grep -q "cannot tell whether" "$T/stderr"

# A loop whose lock guard ends no longer owns the directory, and --stop could not tell it
# from a stranger: it ends itself, so --restart does not put a second writer beside it.
# guard_of — the lock guard of the loop on $T/dir, in GUARD
guard_of() {
    local proc args
    GUARD=''
    for proc in /proc/[0-9]*; do
        args=$({ tr '\0' ' ' <"$proc/cmdline"; } 2>/dev/null)
        [[ $args != *" hold "*"${T##*/}/dir/lock "* ]] || GUARD=${proc#/proc/}
    done
    [[ -n $GUARD ]]
}
fresh
world '[]'
start_loop "$T/loop1" --loop
first=$LOOP_PID
until_ok "a loop whose guard will end owns the directory" pid_is "$first"
until_ok "its lock guard is found" guard_of
kill -KILL "$GUARD"
reap "$first"
check "a loop without its lock guard ends with 3" test "$CODE" == 3
check "and writes ERROR" grep -q "ERROR the lock guard of" "$T/dir/events"

# The wait ends in the same instant as the TERM arrives. On Linux the stand-in for sleep
# shares one CPU with the loop, which is a batch process and so does not push it off that
# CPU when the TERM wakes it: the stand-in has ended before the loop sees the TERM. (At idle
# priority the loop would starve on a busy machine.) Bash loses the end of a background
# child this way, and a loop that asked whether its timer still ran never ended.
fresh
world '[]'
cat >"$FAKE_GH/on-sleep/1" <<'EOF'
if command -v taskset && command -v chrt; then
    cpu=$(taskset -pc "$$") cpu=${cpu##*: } cpu=${cpu%%[,-]*}
    taskset -pc "$cpu" "$$"
    taskset -pc "$cpu" "$PPID"
    chrt -b -p 0 "$PPID"
fi >/dev/null 2>&1
EOF
loop 1
check "a TERM in the instant the wait ends is not lost" test "$CODE" == 130
check "and no second pass runs" test "$(cat "$FAKE_GH/graphql-count")" == 1

# TERM at each point where it could be lost. A function put in through BASH_ENV sends it
# from inside the loop, so that the order does not depend on the machine's speed.
term_at() { # term_at <when> <functions for the loop>
    local began=$SECONDS
    fresh
    world '[]'
    printf 'unset BASH_ENV\n%s\n' "$2" >"$T/term-at"
    BASH_ENV=$T/term-at start_loop "$T/loop1" --loop
    reap "$LOOP_PID"
    check "TERM $1 is sent" test -e "$T/dir/sent"
    check "TERM $1 ends the loop" test "$CODE" == 130
    check "TERM $1 does not wait out the poll" test $((SECONDS - began)) -lt 25
    check "TERM $1 leaves no pid file" test ! -e "$T/dir/pid"
}
# shellcheck disable=SC2016  # the loop under test expands it
term_at "before the lock is confirmed" 'read() {
    if [[ ${FUNCNAME[1]} == take_dir && ! -e $DIR/sent ]]; then : >"$DIR/sent"; kill -TERM "$$"; fi
    builtin read "$@"
}'
check "and no pass starts" test ! -e "$FAKE_GH/graphql-count"
# shellcheck disable=SC2016
term_at "between the look at the flag and the wait" 'sleep() {
    if [[ ${FUNCNAME[1]} == nap && ! -e $DIR/sent ]]; then : >"$DIR/sent"; kill -TERM "$$"; fi
    command sleep "$@"
}'
# shellcheck disable=SC2016
term_at "during the wait" 'sleep() {
    if [[ ${FUNCNAME[1]} == nap && ! -e $DIR/sent ]]; then
        : >"$DIR/sent"
        { command sleep 0.5; kill -TERM "$$"; } &
    fi
    command sleep "$@"
}'
# The guard answers late here, and the second TERM arrives while the loop waits for it.
# shellcheck disable=SC2016
term_at "twice, the second while the lock is given back," 'sleep() {
    if [[ ${FUNCNAME[1]} == nap && ! -e $DIR/sent ]]; then : >"$DIR/sent"; kill -TERM "$$"; fi
    command sleep "$@"
}
printf() {
    if [[ ${FUNCNAME[1]} == cleanup ]]; then
        { command sleep 3; builtin printf "$@"; } &
        { command sleep 0.5; kill -TERM "$$"; } >/dev/null &
        return 0
    fi
    builtin printf "$@"
}'
shep --once
check "a loop that has ended has given its lock back" test "$CODE" == 0

fresh
world '[]'
mkdir -p "$T/dir"
echo 999999 >"$T/dir/pid"
loop 1
check "the pid file of a loop that was killed does not block" test "$CODE" == 130

# --stop while a refresh runs: it finishes and its answer is acted on.
fresh
world "$CONFLICTED"
echo "NEEDS-AGENT 40 conflicts in Majik.Core/Source.cs" >"$FAKE_GH/refresh-40"
: >"$FAKE_GH/refresh-block-40"
start_loop "$T/loop1" --loop
first=$LOOP_PID
until_ok "the refresh starts" called "refresh --rerun-flaky 40"
start_loop "$T/stop" --stop
stopper=$LOOP_PID
until_ok "the stop asks the busy loop to finish" grep -q 'asking the loop' "$T/stop"
sleep 1
check "--stop is still waiting while the refresh runs" kill -0 "$stopper"
: >"$FAKE_GH/refresh-release"
reap "$stopper"
reap "$first"
check "--stop waited for the refresh and its label" called "issues/40/labels"
check "the wake is an event, before STOPPED" events_are "WAKE 40 pr-refresh.sh could not bring it up to date: conflicts in Majik.Core/Source.cs"
check "no marker is left" test ! -e "$T/dir/refreshing/40"

fresh
world '[]'
start_loop "$T/loop1" --loop
first=$LOOP_PID
start_loop "$T/loop2" --loop
second=$LOOP_PID
until_ok "simultaneous starts elect a writer" grep -qF "could not lock" "$T/loop1" "$T/loop2"
until_ok "the elected writer publishes its pid" test -s "$T/dir/pid"
shep --stop
reap "$first"
first_code=$CODE
reap "$second"
check "exactly one simultaneous start acquires the lock" test "$((first_code + CODE))" == 134

# The loop killed outright, its refresh still running: the next one waits for it
# and acts on the answer.
fresh
world "$CONFLICTED"
echo "NEEDS-AGENT 40 conflicts in Majik.Core/Source.cs" >"$FAKE_GH/refresh-40"
: >"$FAKE_GH/refresh-block-40"
start_loop "$T/loop1" --loop
first=$LOOP_PID
until_ok "the refresh starts before the hard kill" called "refresh --rerun-flaky 40"
until_ok "the refresh marker is complete before the hard kill" marked 40
kill -9 "$first"
reap "$first"
echo 1 >"$FAKE_GH/stop-after"
SHEPHERD_NOW=$NOW background bash "$here/pr-shepherd.sh" --loop >"$T/loop2" 2>&1
second=$LOOP_PID
until_ok "the replacement finds the old worker still running" grep -qF '40 RESUMING waiting' "$T/loop2"
: >"$FAKE_GH/refresh-release"
reap "$second"
OUT=$(<"$T/loop2")
check "the next loop waits for the running refresh" has "40 RESUMING waiting"
check "and acts on its answer" called "issues/40/labels"
check "with the wake" test "$(event_count 'WAKE 40 ')" == 1
check "without running it again" test "$(count_calls 'refresh --rerun-flaky 40')" == 1
check "no marker is left" test ! -e "$T/dir/refreshing/40"

# The refresh died with the loop: run again at once, the lost try not counted.
# (A marker of a process that is gone, and the try it left in the state file.)
dead_refresh() { # dead_refresh <answer>
    fresh
    mkdir -p "$T/dir/refreshing" "$T/dir/logs"
    printf '%s\n' conflict "$(printf '%040d' 40)" "it conflicts with main" 1 "$NOW" 999999 >"$T/dir/refreshing/40"
    printf '%s' "$1" >"$T/dir/logs/refresh-40.out"
    echo "try:conflict:40:$(printf '%040d' 40) $NOW" >"$T/state"
    world "$CONFLICTED"
    echo "REFRESHED 40" >"$FAKE_GH/refresh-40"
}
dead_refresh ''
loop 1
check "a refresh that did not finish is run again at once" called "refresh --rerun-flaky 40"
check "and says so" has "did not finish is run again"
check "no marker is left" test ! -e "$T/dir/refreshing/40"
dead_refresh ''
printf 'try:conflict:40:%040d %s\n' 40 "$NOW" 40 "$NOW" >>"$T/state"   # three tries, one of them lost
loop 1
check "the lost try does not count towards the three" called "refresh --rerun-flaky 40"
dead_refresh ''
shep --once
check "--once leaves a marker alone and waits the usual 5 minutes" uncalled "refresh "

dead_refresh 'NEEDS-AGENT 40 conflicts in Majik.Core/Source.cs'
loop 1
check "an answer the killed loop never acted on is acted on" called "issues/40/labels"
check "without running the refresh again" uncalled "refresh "

# A signal that reaches the refresh too (its answer is empty) costs no try.
fresh
world "$CONFLICTED"
echo 30 >"$FAKE_GH/refresh-delay-40"
start_loop "$T/loop1" --loop
first=$LOOP_PID
until_ok "the refresh starts before TERM" called "refresh --rerun-flaky 40"
until_ok "the refresh marker is complete before TERM" marked 40
child=$(tail -1 "$T/dir/refreshing/40")
kill -TERM "$first"
kill -TERM "$child"
reap "$first"
check "the try is taken back" grep -q '^resume:conflict:40:' "$T/state"
check "no label" uncalled "labels"

dead_refresh 'NEEDS-AGENT 40 conflicts in Majik.Core/Source.cs'
world '[{"n":40,"draft":true,"auto":true,"contexts":'"$CI_RED"'}]'
loop 1
check "an orphaned refresh does not label a pull request that became a draft" uncalled "issues/40/labels"

# ---- the state file of the loop before (#5975) ----------------------------------------------------

fresh
world '[]'
rm -rf "$TMPDIR"/pr-shepherd-*
echo "held:1:x $NOW" >"$TMPDIR/pr-shepherd-state-Majik-Gaming-majik"
run_shepherd env -u SHEPHERD_STATE -u SHEPHERD_DIR bash "$here/pr-shepherd.sh" --once
check "the old state file is carried into the new directory" grep -q '^held:1:x ' "$TMPDIR/pr-shepherd-Majik-Gaming-majik/state"

shep --once --dir
check "--dir wants a directory" test "$CODE" == 2
fresh
world '[]'
loop 1 --dir "$T/other dir"
check "--dir names where the files are, spaces too" test -s "$T/other dir/events"

# ---- disk space -------------------------------------------------------------------------------

export SHEPHERD_UMBRELLA="$T/test umbrella"
mkdir -p "$SHEPHERD_UMBRELLA/tools"
touch "$SHEPHERD_UMBRELLA/tools/prune-worktrees.mjs"
cat >"$T/bin/node" <<'EOF'
#!/usr/bin/env bash
[[ $PWD == "$SHEPHERD_UMBRELLA" && $# == 2 && $1 == tools/prune-worktrees.mjs && $2 == --apply ]] || exit 2
echo pruned >>"$FAKE_GH/calls"
if [[ -f $FAKE_GH/prune-block ]]; then
    deadline=$((SECONDS + 30))
    until [[ -f $FAKE_GH/prune-release ]]; do
        ((SECONDS < deadline)) || exit 1
        sleep 0.05
    done
    echo "prune finished" >>"$FAKE_GH/calls"
fi
[[ ! -f $FAKE_GH/prune-fails ]] || { cat "$FAKE_GH/prune-fails" >&2; exit 1; }
echo "removed 2 worktrees, 1.25 GB"
EOF
chmod +x "$T/bin/node"

fresh
world '[]'
shep --once
check "enough disk space leaves worktrees alone" uncalled pruned
check "and the PR pass still runs" last_is QUIET

fresh
world '[]'
SHEPHERD_PRUNE_GIB=999999999 shep --once
check "low disk prunes from the umbrella" called pruned
check "the prune summary is logged" grep -qF "removed 2 worktrees, 1.25 GB" "$T/stderr"
check "space is reported after prune" grep -qF "GiB free after the prune check" "$T/stderr"
check "above the wake threshold the PR pass still runs" last_is QUIET

fresh
world '[]'
SHEPHERD_PRUNE_GIB=999999999 SHEPHERD_WAKE_GIB=999999999 loop 2
check "critically low disk prunes before waking" called pruned
check "DISK is an event of a loop, once in the hour" test "$(event_count DISK)" == 1
check "not an exit: the pull requests are still read" test "$(cat "$FAKE_GH/graphql-count")" == 2
check "no prune marker is left" test ! -e "$T/dir/pruning"
SHEPHERD_PRUNE_GIB=999999999 SHEPHERD_WAKE_GIB=999999999 loop 1
check "a restart within the hour reports no DISK again" test "$(event_count DISK)" == 1
check "and prunes no more" test "$(count_calls pruned)" == 1

fresh
world '[]'
SHEPHERD_PRUNE_GIB=999999999 SHEPHERD_WAKE_GIB=999999999 loop 3 --dry-run
check "a dry loop prints DISK once" test "$(grep -c ' DISK ' <<<"$OUT")" == 1

# Never two prunes at once, also with one that a killed shepherd left.
fresh
world '[]'
mkdir -p "$T/dir"
background bash -c 'exec -a pr-shepherd-prune sleep 45'
other=$LOOP_PID
echo "$other" >"$T/dir/pruning"
SHEPHERD_PRUNE_GIB=999999999 shep --once
check "a prune that runs is not started a second time" uncalled pruned
check "and it says so" grep -qF "a prune is already running" "$T/stderr"
kill "$other" 2>/dev/null
reap "$other"
SHEPHERD_PRUNE_GIB=999999999 shep --once
check "the marker of a prune that is gone does not block" called pruned

# Two separate state directories pointing at the same umbrella share a prune lock.
fresh
world '[]'
: >"$FAKE_GH/prune-block"
SHEPHERD_PRUNE_GIB=999999999 start_loop "$T/loop1" --loop
first=$LOOP_PID
until_ok "the first directory started a prune" called pruned
mkdir -p "$T/other"
SHEPHERD_STATE="$T/other/state" SHEPHERD_PRUNE_GIB=999999999 shep --once --repo Other/Repo --dir "$T/other"
check "a second directory cannot start an overlapping prune" grep -qF "a prune is already running for this umbrella" "$T/stderr"
: >"$FAKE_GH/prune-release"
shep --stop
reap "$first"
check "only one prune ran across the two directories" test "$(count_calls pruned)" == 1

# --stop while it prunes: the prune finishes first.
fresh
world '[]'
: >"$FAKE_GH/prune-block"
SHEPHERD_PRUNE_GIB=999999999 start_loop "$T/loop1" --loop
first=$LOOP_PID
until_ok "the prune starts" called pruned
start_loop "$T/stop" --stop
stopper=$LOOP_PID
until_ok "the stop asks the pruning loop to finish" grep -q 'asking the loop' "$T/stop"
sleep 1
check "--stop is still waiting while the prune runs" kill -0 "$stopper"
: >"$FAKE_GH/prune-release"
reap "$stopper"
reap "$first"
check "--stop waited for the prune" called "prune finished"
check "and it was logged as done" grep -qF "removed 2 worktrees" "$T/loop1"
check "before any pull request was read" test ! -e "$FAKE_GH/graphql-count"
check "no prune marker is left" test ! -e "$T/dir/pruning"

fresh
touch "$FAKE_GH/prune-fails"
SHEPHERD_PRUNE_GIB=999999999 SHEPHERD_WAKE_GIB=999999999 shep --once
check "a prune failure is logged" grep -qF "worktree prune failed" "$T/stderr"
check "and still wakes if space is critical" has "DISK "

fresh
world '[]'
echo 'gh: You have exceeded a secondary rate limit (HTTP 403)' >"$FAKE_GH/prune-fails"
SHEPHERD_PRUNE_GIB=999999999 loop 2
check "a refused prune pauses before the first read and then resumes" test "$(event_count PAUSED) $(event_count RESUMED) $(cat "$FAKE_GH/graphql-count")" == "1 1 1"

fresh
world '[]'
SHEPHERD_PRUNE_GIB=999999999 shep --once --dry-run
check "a dry run reports the prune" grep -qF "would prune finished worktrees" "$T/stderr"
check "a dry run leaves worktrees alone" uncalled pruned
check "and performs the PR pass" last_is QUIET

# A prune takes minutes and reads GitHub: once an hour, however low the disk stays.
pruned_times() { [[ $(count_calls pruned) == "$1" ]]; }
disk_at() { SHEPHERD_PRUNE_GIB=999999999 SHEPHERD_WAKE_GIB=${2:-0} NOW=$1 shep --once; }
fresh
world '[]'
disk_at 1800000000
disk_at 1800000090
check "a second pass does not prune again" pruned_times 1
check "and still reads the pull requests" last_is QUIET
disk_at 1800003599
check "nor just before the hour" pruned_times 1
disk_at 1800003600
check "an hour later it prunes again" pruned_times 2

# A DISK wake too: the session restarts the shepherd, which must go on watching.
fresh
world '[]'
disk_at 1800000000 999999999
check "the first pass below the wake threshold wakes" has "DISK "
disk_at 1800000090 999999999
check "a restart straight after does not wake again" lacks "DISK "
check "and watches the pull requests" last_is QUIET
check "without another prune" pruned_times 1
disk_at 1800003600 999999999
check "still critical an hour later it wakes again" has "DISK "

fresh
world '[]'
disk_at 1800000000 999999999
disk_at 1800000090 0
disk_at 1800000180 999999999
check "after space recovers, the next fall wakes at once" has "DISK "

fresh
SHEPHERD_WAKE_GIB=1 shep --once
check "a wake threshold above the prune threshold is refused" test "$CODE" == 2

# ---- drafts (majik.project#203) -------------------------------------------------------------------

# draft <number> <contexts> [more fields]
draft() { echo '[{"n":'"$1"',"draft":true,"contexts":'"$2${3:+,$3}"'}]'; }
CI_CONTRACT_RED=${CI_GREEN%]}',["client-contract","COMPLETED","FAILURE"]]'
CI_CONTRACT_RUNNING=${CI_GREEN%]}',["client-contract","IN_PROGRESS",""]]'
CI_GREEN_AND_NEUTRAL=${CI_GREEN%]}',["client-contract","COMPLETED","SUCCESS"],["claude","COMPLETED","NEUTRAL"]]'
CI_SIDE_RED=${CI_GREEN%]}',["security/snyk","COMPLETED","FAILURE"]]'

# Red seconds ago with a shard still running, or nothing reported: the builder's. No
# refresh, no label, no comment, and no event yet (the RED event: the end of this file).
for spec in "$(draft 100 "$CI_RED")" "$(draft 100 "$CI_RED" '"auto":true,"labels":["shepherd"]')" \
    "$(draft 100 '[]' '"auto":true,"committed":900,"updated":900')"; do
    fresh
    now_is 1800000000
    world "$spec"
    loop 2
    check "a draft that is not green yet: no event" events_are ""
    check "and nothing written or refreshed" test ! -s "$FAKE_GH/calls"
done
fresh
world "$(draft 100 "$CI_RED")"
shep --once 100 --wake-on-merge 100
check "a named red draft is only a draft" has "100 WAITING (draft)"
check "no wake for it" last_is "QUIET"

# Green: one event for each head, without the pull request being named.
fresh
world "$(draft 101 "$CI_GREEN")"
loop 3
check "a green draft is ready for review, said once" events_are "READY 101 draft is green: ready for review (0000000); $UNSAID"
check "nothing is written to GitHub: it is not marked ready" test ! -s "$FAKE_GH/calls"
loop 1
check "not again after a restart" test "$(event_count READY)" == 1
now_is $((1800000000 + 6 * 86400))
loop 1
check "nor days later, when other state lines are pruned" test "$(event_count READY)" == 1
now_is 1800000000
world "$(draft 101 "$CI_GREEN" '"sha":"beef123456"')"
loop 1
check "a new head that is green is said again" test "$(event_count READY)" == 2

# A green draft that conflicts is the watcher's to refresh when it can (it says so once),
# its builder's when it must not touch it, and its holder's with a hold (#6178).
fresh
legacy_conflicts='"mergeable":"CONFLICTING","labels":["hold-auto"]'
world '[{"n":111,"draft":true,"contexts":'"$CI_CONTRACT_RUNNING"',"mergeable":"CONFLICTING","auto":true},
        {"n":112,"draft":true,"contexts":'"$CI_GREEN"',"mergeable":"UNKNOWN","mss":"DIRTY","labels":["hold"]},
        {"n":113,"draft":true,"contexts":'"$CI_GREEN"','"$legacy_conflicts"'}]'
excluded_111='draft conflicts with main and the watcher does not refresh it (auto-merge is set): its builder resolves (head 0000000, built by unknown)'
held_112='conflicts with main; the holder refreshes (head 0000000, notify its reviewer now)'
loop 1
check "the first poll says each draft's conflict once, without READY" events_are \
    "WAKE 111 $excluded_111|HELD 112 $held_112|REFRESH 113 draft conflicts with main, pending 0000000 on bbbbbbb"
check "the conflict events only use the open-list poll" test "$(cat "$FAKE_GH/graphql-count")" == 1
loop 2
check "later passes and restarts do not repeat them" test "$(event_count WAKE) $(event_count HELD) $(event_count REFRESH)" == "1 1 1"
check "no GitHub writes or refreshes yet: the draft's head has not stood 180 seconds" test ! -s "$FAKE_GH/calls"
world '[{"n":111,"draft":true,"contexts":'"$CI_CONTRACT_RUNNING"',"mergeable":"CONFLICTING","auto":true},
        {"n":112,"draft":true,"contexts":'"$CI_GREEN"',"mergeable":"UNKNOWN","mss":"DIRTY","labels":["hold"]}]'
now_is $((1800000000 + 6 * 86400))
loop 1
check "state pruning and the quiet timer do not repeat them" test "$(event_count WAKE) $(event_count HELD)" == "1 1"
check "nothing is written or refreshed for them" test ! -s "$FAKE_GH/calls"
now_is 1800000000
world "$(draft 113 "$CI_GREEN" '"labels":["hold-auto"]')"
loop 1 113
check "the same green head is READY once the conflict clears" test "$(event_count 'READY 113 ')" == 1
world "$(draft 113 "$CI_GREEN" "${legacy_conflicts},\"sha\":\"beef123456\",\"auto\":true")"
loop 1 113
check "a new conflicting head that the watcher must not refresh gets its own wake" test "$(event_count 'WAKE 113 ')" == 1
check "neither recovery nor the new conflict writes to GitHub" test ! -s "$FAKE_GH/calls"
now_is 1800000000

# main moved and GitHub is recomputing mergeability for these same heads.
fresh
for status in CONFLICTING UNKNOWN; do
    world '[{"n":116,"draft":true,"contexts":'"$CI_GREEN"',"mergeable":"'"$status"'","mss":"UNKNOWN"},
            {"n":117,"draft":true,"contexts":'"$CI_GREEN"',"mergeable":"'"$status"'","mss":"UNKNOWN"}]'
    loop 1
done
check "unknown mergeability keeps both drafts waiting" events_are \
    "REFRESH 116 draft conflicts with main, pending 0000000 on bbbbbbb|REFRESH 117 draft conflicts with main, pending 0000000 on bbbbbbb"
world '[{"n":116,"draft":true,"contexts":'"$CI_GREEN"',"mergeable":"CONFLICTING","mss":"DIRTY"},
        {"n":117,"draft":true,"contexts":'"$CI_GREEN"',"mergeable":"MERGEABLE","mss":"UNKNOWN"}]'
loop 2
check "conflicting, unknown, conflicting gives no READY" test "$(event_count 'READY 116 ')" == 0
check "the second conflict reading does not say it again" test "$(event_count 'REFRESH 116 ')" == 1
check "conflicting, unknown, mergeable gives one READY on the same head" test "$(event_count 'READY 117 ')" == 1
check "four draft passes make four open-list reads" test "$(cat "$FAKE_GH/graphql-count")" == 4
check "mergeability recovery does not run another GitHub query" test ! -f "$FAKE_GH/lookup-count"
check "mergeability recovery does not write or refresh" test ! -s "$FAKE_GH/calls"

fresh
world "$(draft 118 '[]' '"mergeable":"CONFLICTING"')"
loop 1
world "$(draft 118 '[]' '"mergeable":"UNKNOWN","mss":"UNKNOWN"')"
loop 1
check "the conflicted draft is no red draft with a quiet timer: the watcher refreshes it" test "$(grep -c '^needs:118:' "$T/state" || true)" == 0
check "its head is being watched" grep -q '^hseen:118:' "$T/state"

fresh
CI_REQUIRED_RERUN=${CI_GREEN%]}',["build-test","IN_PROGRESS",""]]'
world '[{"n":114,"draft":true,"contexts":'"$CI_NO_BUILD_TEST"',"mergeable":"CONFLICTING"},
        {"n":115,"draft":true,"contexts":'"$CI_REQUIRED_RERUN"',"mergeable":"CONFLICTING"}]'
loop 1
check "missing or running checks do not matter to a conflicted draft: no wake, a pending refresh" events_are \
    "REFRESH 114 draft conflicts with main, pending 0000000 on bbbbbbb|REFRESH 115 draft conflicts with main, pending 0000000 on bbbbbbb"

fresh
world "$(draft 102 "$CI_GREEN_AND_NEUTRAL")"
shep --once
check "neutral and skipped checks are green; --once wakes" last_is "WAKE 102 (draft is green: ready for review (0000000); $UNSAID)"
check "with its line" has "102 READY draft is green"

# Not green: running, red (a check that is not required too) or absent.
for what in "$CI_RUNNING" "$CI_NO_BUILD_TEST" "$CI_SIDE_RED" "$CI_CONTRACT_RUNNING" "$SIDE_ONLY" \
    '[["build-test","COMPLETED","SUCCESS"]]' '[["build-test","COMPLETED","SKIPPED"],["dco","COMPLETED","SUCCESS"]]'; do
    fresh
    world "$(draft 103 "$what")"
    shep --once
    check "not ready: ${what:0:60}" test "$OUT" == QUIET
done
fresh
world "$(draft 104 "$CI_GREEN" '"labels":["needs-agent"]')"
shep --once
check "a green draft an agent has is not reported" lacks "104 READY"
fresh
world '[{"n":105,"contexts":'"$CI_GREEN"',"committed":30,"updated":30}]'
shep --once
check "out of draft and just pushed: not READY yet" lacks "READY"

fresh
world "$(draft 106 "$CI_CONTRACT_RED")"
loop 3
check "only client-contract red: woken once to read its log" events_are \
    "WAKE 106 draft is green but client-contract is red: its log says which side broke (0000000)"
world "$(draft 106 "$CI_GREEN")"
loop 1
check "and READY when a re-run passes on the same head" test "$(event_count 'READY 106 ')" == 1

fresh
world "$(draft 110 "$CI_GREEN" '"check_sha":"previous"')"
shep --once
check "checks on a previous head cannot make a draft ready" last_is "QUIET"
world "$(draft 110 "$CI_GREEN" '"more_checks":true')"
shep --once
check "a truncated check rollup cannot make a draft ready" last_is "QUIET"

fresh
world '[]'
cp "$FAKE_GH/graphql.json" "$T/page1"
world "$(draft 110 "$CI_GREEN")"
printf '[%s,%s]\n' "$(cat "$T/page1")" "$(cat "$FAKE_GH/graphql.json")" >"$FAKE_GH/pages"
mv "$FAKE_GH/pages" "$FAKE_GH/graphql.json"
shep --once
check "drafts beyond the first open PR page are evaluated" has "110 READY draft is green"

# A draft whose builder stopped: red or conflicted and quiet wakes once, no label.
fresh
at 0 "$(draft 107 "$CI_RED")"
at 44 "$(draft 107 "$CI_RED")"
check "a red draft does not wake before the quiet time" last_is "QUIET"
at 46 "$(draft 107 "$CI_RED")"
check "quiet for 46 minutes: woken" last_is "WAKE 107 (red draft, no activity for 46 min)"
check "as a draft" has "107 DRAFT-RED red draft"
check "with no label or comment" test ! -s "$FAKE_GH/calls"
at 100 "$(draft 107 "$CI_RED")"
check "once for each head" last_is "QUIET"
fresh
stale_conflict=$(draft 108 "$CI_GREEN" '"mergeable":"CONFLICTING","check_sha":"previous"')
at 0 "$stale_conflict"
check "checks on a previous head cannot trigger an immediate conflict wake" last_is "QUIET"
at 46 "$stale_conflict"
check "a conflicted draft left standing is refreshed by the watcher, not timed as a red draft" called "--prepare"
check "and it is no red draft wake" lacks "red draft"
fresh
at 0 "$(draft 109 "$CI_RUNNING")"
at 100 "$(draft 109 "$CI_RUNNING")"
check "a draft with checks running is not timed" last_is "QUIET"
NOW=1800000000

# ---- a draft whose builder is still at work (359442353) --------------------------------
WORKING='"body":"<!-- builder:working -->\nBuilt by: Claude","committed":600'
DONE_TEXT='"body":"Built by: Claude","committed":600'
fresh
world '[{"n":140,"draft":true,"contexts":'"$CI_GREEN,$WORKING"'},
        {"n":141,"draft":true,"contexts":'"$CI_GREEN,$WORKING"'},
        {"n":143,"draft":true,"contexts":'"$CI_CONTRACT_RED,$WORKING"'},
        {"n":144,"draft":true,"contexts":'"$CI_GREEN"',"body":"Built by: Claude\n<!-- builder:working -->"},
        {"n":145,"contexts":'"$CI_GREEN"',"body":"<!-- builder:working -->"}]'
loop 2
check "a line that is not the first, or a pull request out of draft, is READY as before; the others are not said" \
    events_are "READY 144 draft is green: ready for review (0000000); route reviewer; built by claude, review with codex|READY 145 green, out of draft, no reviewer: start one (0000000); $UNSAID"
check "and nothing is recorded as said for them" test "$(grep -cE '^(ready|contract|draft-red):14[013]:' "$T/state")" == 0
world '[{"n":140,"draft":true,"contexts":'"$CI_GREEN,$DONE_TEXT"'},
        {"n":141,"draft":true,"contexts":'"$CI_GREEN,$DONE_TEXT"',"sha":"beef123456"},
        {"n":143,"draft":true,"contexts":'"$CI_CONTRACT_RED,$DONE_TEXT"'}]'
loop 2
check "the line taken out: the head that was held back is READY once" test "$(event_count 'READY 140 ')" == 1
check "and a new head with it is READY once" test "$(event_count 'READY 141 ')" == 1
check "and a red client-contract wakes once" test "$(event_count 'WAKE 143 ')" == 1

CI_CHECK_RED='[["dco","COMPLETED","SUCCESS"],["core-tests (engine)","COMPLETED","FAILURE"],["build-test","COMPLETED","FAILURE"]]'
fresh
at 0 "$(draft 142 "$CI_CHECK_RED" "$WORKING")"
check "a red draft whose builder is at work: no RED" lacks "142 RED"
at 46 "$(draft 142 "$CI_CHECK_RED" "$WORKING")"
check "and no DRAFT-RED after the quiet time" last_is "QUIET"
at 47 "$(draft 142 "$CI_CHECK_RED" "$DONE_TEXT")"
check "the line taken out: RED for the same head" has "142 RED "
check "and the quiet time starts only now" lacks "142 DRAFT-RED"
at 93 "$(draft 142 "$CI_CHECK_RED" "$DONE_TEXT")"
check "RED once" lacks "142 RED "
check "then the quiet wake as before" has "142 DRAFT-RED red draft, no activity for 46 min"

# A rollup for the previous commit cannot start the current head's clock.
NOW=1800000000
fresh
world "$(draft 147 "$CI_RUNNING" '"body":"<!-- builder:working -->","committed":10800,"check_sha":"previous"')"
loop 1
check "a previous commit's age cannot wake for the current head" events_are ""
world "$(draft 147 "$CI_GREEN" '"body":"<!-- builder:working -->","committed":10800')"
loop 2
check "the current head can still wake once when its own commit is old enough" events_are \
    "WAKE 147 its text still says that the builder is at work, last commit 180 min ago"

# A builder that died: one wake for each head, three hours after its commit.
NOW=1800000000
fresh
world "$(draft 146 "$CI_GREEN" '"body":"<!-- builder:working -->","committed":10799')"
loop 1
check "no wake for the line before three hours" events_are ""
now_is 1800000001
loop 2
check "three hours after the commit: one wake" events_are \
    "WAKE 146 its text still says that the builder is at work, last commit 180 min ago"
now_is $((1800000000 + 6 * 86400))
loop 1
check "once for each head, also days later when other state lines are pruned" test "$(event_count WAKE)" == 1
world "$(draft 146 "$CI_GREEN" '"body":"<!-- builder:working -->","committed":10800,"sha":"beef123456"')"
loop 1
check "a new head left with the line is said again" test "$(event_count WAKE)" == 2
NOW=1800000000

# The script is a script: executable, LF, no tab in the middle of a bash line it
# relies on.
check "no CR in the script" test "$(tr -cd '\r' <"$here/pr-shepherd.sh" | wc -c)" -eq 0
# A single poll sees unknown mergeability across the review and triage paths.
fresh
PENDING_MERGEABILITY='[
    {"n":231,"contexts":'"$CI_GREEN"'},
    {"n":232,"contexts":'"$CI_GREEN"',"labels":["hold"]},
    {"n":233,"contexts":'"$CI_GREEN"',"comments":["<!-- review:start --> Reviewing."]},
    {"n":234,"contexts":'"$CI_GREEN"',"comments":["<!-- review:start --> Reviewing."]},
    {"n":235,"contexts":'"$CI_GREEN"',"auto":true},
    {"n":236,"contexts":'"$CI_GREEN"',"labels":["shepherd"]},
    {"n":237,"contexts":'"$CI_GREEN"',"queue":true,"queue_state":"UNMERGEABLE","position":2},
    {"n":238,"contexts":'"$CI_GREEN"',"queue":true}
]'
number_field='"n":'
unknown_fields='"mergeable":"UNKNOWN","mss":"UNKNOWN",'
world "${PENDING_MERGEABILITY//"$number_field"/"$unknown_fields$number_field"}"
echo "SKIPPED 235 (up to date with main; re-enqueued)" >"$FAKE_GH/refresh-235"
shep --once --wake-on-merge 234
check "unknown mergeability gives no READY out of draft" lacks "231 READY"
now_is $((NOW + 200))
shep --once --wake-on-merge 234
check "unknown mergeability does not claim a held conflict" lacks "HELD 232"
check "unknown mergeability defers unqueued labels for ordinary and named pull requests" lacks "UNQUEUED"
check "unknown mergeability does not assume an unmergeable entry can merge with main" lacks "no conflict with main"
check "a normal queue status is still reported with unknown mergeability" has "238 MERGING"
check "unknown mergeability causes no refresh or labels" test ! -s "$FAKE_GH/calls"
check "two passes make two reads with no tracked number lookup" test "$(cat "$FAKE_GH/graphql-count") $(lookups)" == "2 0"
held_field='"n":232'
dirty_fields='"mergeable":"UNKNOWN","mss":"DIRTY",'
world "${PENDING_MERGEABILITY/"$held_field"/"$dirty_fields$held_field"}"
shep --once --wake-on-merge 234
check "known mergeable out of draft gives READY" has "231 READY"
check "a known dirty status triggers HELD even while mergeable is unknown" has "HELD 232"
check "known mergeability resumes ordinary unqueued triage" has "233 UNQUEUED"
check "known mergeability resumes named unqueued triage" has "234 UNQUEUED"
check "known mergeability resumes stalled auto-merge handling" called "refresh --rerun-flaky 235"
check "known mergeability resumes opted-in idle triage" has "236 IDLE"
check "known mergeable queue entry waits for entries ahead" has "237 UNMERGEABLE (no conflict with main:"
now_is 1800000000

# ---- reviewers: READY, the route and the builder; the shepherd holds nothing (#204) ---------

# The shepherd writes no label of its own and no comment, and removes none: whatever
# a pass does about reviewers, the stand-in gh sees no write at all.
no_writes() { test ! -s "$FAKE_GH/calls"; }
green_pr() { echo '[{"n":'"$1"',"contexts":'"$CI_GREEN${2:+,$2}"'}]'; }
described() { # described <number> <body> <commit message> <path>... — what the query about it answers
    local number=$1
    shift
    "$PY" -I - "$FAKE_GH/graphql.json" "$number" "$@" <<'PY'
import json, sys
from pathlib import Path
file, number, body, message, *paths = sys.argv[1:]
path = Path(file)
answer = json.loads(path.read_text(encoding='utf-8'))
pull = next(p for p in answer['data']['repository']['pullRequests']['nodes'] if p['number'] == int(number))
pull['body'] = body
pull['builderCommits'] = {'nodes': [{'commit': {'message': message}}]}
pull['files'] = {'pageInfo': {'hasNextPage': False}, 'nodes': []}
for name in paths:
    if name == '--more-files':
        pull['files']['pageInfo']['hasNextPage'] = True
    else:
        change, _, name = name.partition(':') if ':' in name else ('MODIFIED', '', name)
        pull['files']['nodes'].append({'path': name, 'changeType': change})
pull['changedFiles'] = 101 if pull['files']['pageInfo']['hasNextPage'] else len(pull['files']['nodes'])
path.write_text(json.dumps(answer), encoding='utf-8')
PY
}
ready_line() { grep -F "$1 READY" <<<"$OUT"; }
ready_has() { ready_line "$1" | grep -qF -- "$2"; }

# Missing labels can conceal a builder assignment or review hold. Wait for
# complete evidence before advertising the same head as ready for review.
fresh
world '[{"n":241,"draft":true,"more_labels":true,"contexts":'"$CI_GREEN"'},{"n":242,"more_labels":true,"contexts":'"$CI_GREEN"'}]'
loop 3
check "truncated labels defer review routing for a draft" test "$(event_count 'READY 241 ')" == 0
check "truncated labels defer review routing out of draft" test "$(event_count 'READY 242 ')" == 0
check "a draft with incomplete labels gives one explanation" test "$(event_count 'WAKE 241 green; read all labels')" == 1
check "an open PR with incomplete labels gives one explanation" test "$(event_count 'WAKE 242 green; read all labels')" == 1
check "incomplete label evidence never writes to GitHub" no_writes
world '[{"n":241,"draft":true,"labels":["needs-agent"],"contexts":'"$CI_GREEN"'},{"n":242,"labels":["hold"],"contexts":'"$CI_GREEN"'}]'
loop 1
check "newly visible builder assignment still blocks review" test "$(event_count 'READY 241 ')" == 0
check "newly visible review hold still blocks routing" test "$(event_count 'READY 242 ')" == 0
world '[{"n":241,"draft":true,"contexts":'"$CI_GREEN"'},{"n":242,"contexts":'"$CI_GREEN"'}]'
loop 2
check "complete labels restore draft review routing on the same head" test "$(event_count 'READY 241 ')" == 1
check "complete labels restore open PR review routing on the same head" test "$(event_count 'READY 242 ')" == 1
check "review routing never writes to GitHub" no_writes

dead_refresh 'NEEDS-AGENT 40 conflicts in Majik.Core/Source.cs'
world '[{"n":40,"more_labels":true,"contexts":'"$CI_GREEN"'}]'
loop 1
check "partial labels defer the side effects of an interrupted refresh" no_writes
check "partial labels preserve the refresh result for another pass" test -f "$T/dir/refreshing/40"
world "$CONFLICTED"
loop 1
check "complete labels let the same refresh result resume once" test "$(count_calls 'issues/40/labels')" == 1
check "resumed refresh consumes its marker" test ! -e "$T/dir/refreshing/40"

fresh
world '[{"n":243,"started":true,"more_labels":true,"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
loop 1
check "a partial label list cannot schedule unqueued triage" no_writes
check "the partial read explains why it deferred triage" has 'read all labels before assigning a reviewer'

fresh
world '[{"n":244,"labels":["hold"]}]'
loop 1
world '[{"n":244,"more_labels":true}]'
loop 1
check "an unread hold is not recorded as removed" test "$(grep -c '^hclear:244 ' "$T/state" || true)" == 0
world '[{"n":244,"sha":"beef","labels":["hold"]}]'
loop 1
check "a complete held head still wakes after an incomplete label read" test "$(event_count 'WAKE 244 held head changed 0000000 -> beef')" == 1
check "a truncated held head has no write side effects" no_writes

fresh
world '[{"n":245,"labels":["hold"],"more_labels":true},{"n":246,"labels":["hold"],"more_labels":true,"mergeable":"CONFLICTING","mss":"DIRTY"}]'
loop 1
check "a visible hold still reports a conflict on an incomplete label page" test "$(event_count 'HELD 246 ')" == 1
world '[{"n":245,"sha":"beef","labels":["hold"]},{"n":246,"labels":["hold"],"mergeable":"CONFLICTING","mss":"DIRTY"}]'
loop 1
check "a visible hold on the partial page preserves its earlier head" test "$(event_count 'WAKE 245 held head changed 0000000 -> beef')" == 1
check "positive hold observations only report" no_writes

fresh
label_clock=$NOW
world '[{"n":247,"labels":["needs-agent"],"more_labels":true},{"n":248,"labels":["hold"],"more_labels":true}]'
loop 1
now_is "$((label_clock + 46 * 60))"
world '[{"n":247,"labels":["needs-agent"]},{"n":248,"labels":["hold"]}]'
loop 1
check "a visible agent label starts its inactivity timer on a partial page" test "$(event_count 'WAKE 247 needs-agent, no activity for 46 min')" == 1
now_is "$((label_clock + 47 * 60))"
world '[{"n":247,"labels":["needs-agent"]},{"n":248,"labels":["hold"]}]'
loop 1
check "a visible hold starts its inactivity timer on a partial page" test "$(event_count 'WAKE 248 hold, no activity for 47 min')" == 1
check "agent timing does not write after incomplete observations" no_writes
now_is "$label_clock"

fresh
world '[{"n":247,"labels":["needs-agent"],"more_labels":true},{"n":248,"labels":["hold"],"more_labels":true},{"n":249,"labels":["hold"],"more_labels":true}]'
loop 1
now_is "$((label_clock + 46 * 60))"
loop 1
check "a visible agent wakes even while the label page stays incomplete" test "$(event_count 'WAKE 247 needs-agent, no activity for 46 min')" == 1
check "a visible hold still confirms the inactivity alert on a later pass" test "$(event_count 'WAKE 248 hold, no activity')" == 0
now_is "$((label_clock + 47 * 60))"
world '[{"n":247,"labels":["needs-agent"],"more_labels":true},{"n":248,"labels":["hold"],"more_labels":true},{"n":249,"more_labels":true}]'
loop 1
check "a visible hold wakes after confirmation while the label page stays incomplete" test "$(event_count 'WAKE 248 hold, no activity for 47 min')" == 1
check "an omitted hold does not confirm a pending inactivity wake" test "$(event_count 'WAKE 249 hold, no activity')" == 0
now_is "$((label_clock + 60 * 60))"
loop 1
check "incomplete label pages do not repeat a visible agent wake" test "$(event_count 'WAKE 247 needs-agent, no activity')" == 1
check "incomplete label pages do not repeat a visible hold wake" test "$(event_count 'WAKE 248 hold, no activity')" == 1
check "inactivity alerts from incomplete reads only report" no_writes
now_is "$label_clock"

# A new pull request is not held by the shepherd: no label, no comment, however often it looks.
fresh
world "$(draft 200 "$CI_RUNNING")"
shep --once
check "a new draft: nothing is written" no_writes
check "a new draft is not held" uncalled "labels"
now_is $((1800000000 + 6 * 86400))
shep --once
check "days later too" no_writes
now_is 1800000000

# Out of draft with no reviewer: READY, once per head, and nothing written.
fresh
world "$(green_pr 201)"
shep --once
check "a green pull request with no reviewer is READY" has "201 READY green, out of draft, no reviewer: start one (0000000); $UNSAID"
check "and nothing is written to GitHub" no_writes
world "$(green_pr 201)"
shep --once
check "said once" lacks "READY"
check "later passes leave the same head waiting for review without writing" no_writes
world '[{"n":201,"sha":"beef","contexts":'"$CI_GREEN"'}]'
shep --once
check "an unreviewed new head is READY" has "201 READY"
world '[{"n":201,"sha":"beef","comments":["<!-- review:start --> Review started."],"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
shep --once
check "after a review starts the normal unqueued triage applies" has "201 UNQUEUED green for 25 min"
check "unqueued triage applies needs-agent" called "issues/201/labels -f labels[]=needs-agent"
check "no hold label and no DELETE" test "$(count_calls "labels[]=hold")" == 0 -a "$(count_calls "DELETE")" == 0

# The draft was reported: marking it ready (and the session's hold) does not report it again.
fresh
world "$(draft 202 "$CI_GREEN")"
loop 1
world '[{"n":202,"labels":["hold"],"contexts":'"$CI_GREEN"'}]'
loop 1
check "a READY draft that left draft is not READY again" test "$(event_count READY)" == 1
fresh
world "$(draft 202 "$CI_GREEN")"
loop 1
world '[{"n":202,"contexts":'"$CI_GREEN"'}]'
loop 1
check "with no hold either, the state keeps it to one READY for the head" test "$(event_count READY)" == 1

# A hold (the session's, put on when it marks a pull request ready) says a reviewer is on it.
fresh
world "$(green_pr 202 '"labels":["hold"]')"
shep --once
check "a held pull request out of draft is not READY" lacks "202 READY"
check "and the shepherd writes nothing to it" no_writes

# Somebody has it, or asked for it to merge: no READY, nothing written.
for more in '"auto":true' '"queue":true' '"labels":["shepherd"]' '"labels":["needs-agent"]' '"labels":["hold"]' \
    '"event":["REMOVED","manual",90000]' '"comments":["<!-- review:start --> Review started."]'; do
    fresh
    world "$(green_pr 203 "$more"',"committed":900,"updated":900')"
    shep --once
    check "no READY: $more" lacks "203 READY"
    check "nothing written: $more" no_writes
done
# A comment that only quotes the marker starts no review.
fresh
world "$(green_pr 203 '"comments":["post <!-- review:start --> before you read"]')"
shep --once
check "a quoted marker is no review" has "203 READY"
# The comment that started the review may leave the page of comments read.
fresh
world "$(green_pr 204 '"comments":["<!-- review:start --> Review started."]')"
shep --once
world "$(green_pr 204 '"sha":"cafe"')"
shep --once
check "a review once seen is remembered after a new head and an omitted marker" lacks "204 READY"

# After a lost state directory, "once for each head" cannot be read from the state:
# what GitHub says (a review start, a hold) still stops READY; where it says nothing,
# one READY repeats. Never a write.
fresh
world "$(green_pr 205 '"comments":["<!-- review:start --> Review started."]')"
shep --once
rm -f "$T/state"
shep --once
check "lost state: a head with a review start is not READY again" lacks "205 READY"
fresh
world "$(green_pr 205 '"labels":["hold"]')"
shep --once
rm -f "$T/state"
shep --once
check "lost state: a held pull request out of draft is not READY again" lacks "205 READY"
fresh
world "$(green_pr 205 '"committed":1500,"updated":1500')"
shep --once
check "(READY the first time)" has "205 READY"
rm -f "$T/state"
shep --once
check "lost state: with neither, one READY repeats" has "205 READY"
shep --once
check "and once only" lacks "205 READY"
check "and writes nothing" no_writes
fresh
world "$(draft 205 "$CI_GREEN" '"labels":["hold"]')"
shep --once
rm -f "$T/state"
shep --once
check "lost state: a held draft repeats one READY (a hold does not hide a draft)" has "205 READY"
check "and writes nothing" no_writes
fresh
world "$(draft 205 "$CI_GREEN" '"comments":["<!-- review:start --> Review started."]')"
shep --once
rm -f "$T/state"
shep --once
check "lost state: a draft with a review start is not READY" lacks "205 READY"

fresh
world "$(green_pr 205 '"committed":30,"updated":30')"
shep --once
check "out of draft and just pushed: not READY yet, auto-merge may be on its way" lacks "205 READY"
world "$(green_pr 205)"
shep --once
check "READY after the grace period" has "205 READY"

# A red pull request out of draft is not READY, and not held by the shepherd.
fresh
world '[{"n":206,"contexts":'"$CI_RED"'}]'
shep --once
check "a red one is not READY" lacks "206 READY"
check "and not held" uncalled "labels -f labels[]=hold"

# The shepherd never removes a hold, nor puts one on: not when the pull request is asked to merge either.
for asked in '"auto":true' '"queue":true' '"event":["REMOVED","failed checks",60]'; do
    fresh
    world "$(green_pr 213 '"labels":["hold"],'"$asked")"
    shep --once
    shep --once
    check "a hold stays when asked to merge: $asked" uncalled "DELETE"
    check "and no label is added: $asked" uncalled "labels -f"
done

# "hold" on a draft changes nothing: it is READY, and timed when red.
fresh
world "$(draft 207 "$CI_GREEN" '"labels":["hold"]')"
shep --once
check "a green draft with the label hold is READY" has "207 READY draft is green"
fresh
world "$(draft 207 "$CI_GREEN" '"labels":["needs-agent"]')"
shep --once
check "a green draft with needs-agent has an agent: not READY" lacks "207 READY"
fresh
at 0 "$(draft 208 "$CI_RED" '"labels":["hold"]')"
at 46 "$(draft 208 "$CI_RED" '"labels":["hold"]')"
check "a red draft with the label hold that stays quiet wakes" last_is "WAKE 208 (red draft, no activity for 46 min)"
fresh
world "$(draft 209 "$CI_GREEN" '"labels":["hold"],"mergeable":"CONFLICTING"')"
shep --once
check "a conflicted held draft is its holder's: HELD, at once" has "HELD 209 conflicts with main; the holder refreshes (head 0000000, notify its reviewer now)"
check "and the watcher does not touch it" uncalled "--prepare"

fresh
world "$(draft 207 "$CI_GREEN" '"labels":["hold"],"comments":["<!-- review:start --> Review started."]')"
shep --once
check "a draft with a review start is not READY" lacks "207 READY"

# A review that started on an earlier head, and the pull request went back to its
# builder as a draft (#6214): the review is over, so its next green head is READY.
# What the review comments say: the start of a review, and a verdict on the old head.
REVIEW_OVER='{"body":"<!-- review:start --> Review started.","posted":7200},{"body":"<!-- review:approved '"$(printf '%040d' 9)"' -->","posted":7100}'
fresh
world "$(draft 220 "$CI_GREEN" '"drafted":6000,"committed":1500,"updated":1500,"comments":['"$REVIEW_OVER"']')"
shep --once
check "review started, back to draft, new green head: READY" has "220 READY draft is green: ready for review (0000000)"
check "and nothing is written" no_writes
shep --once
check "once for the head" lacks "220 READY"
fresh
world "$(draft 221 "$CI_GREEN" '"drafted":6000,"committed":1500,"updated":1500,"labels":["hold"],"comments":['"$REVIEW_OVER"']')"
shep --once
check "a hold (put on or removed since) changes nothing on a draft" has "221 READY draft is green"
fresh
world "$(draft 222 "$CI_GREEN" '"committed":1500,"updated":1500,"comments":['"$REVIEW_OVER"']')"
shep --once
check "the same review, never converted to draft: no READY" lacks "222 READY"
fresh
world "$(draft 223 "$CI_RED" '"drafted":6000,"committed":1500,"updated":1500,"comments":['"$REVIEW_OVER"']')"
shep --once
check "back to draft and still red: no READY" lacks "223 READY"
fresh
world "$(draft 224 "$CI_GREEN" '"drafted":6000,"committed":1500,"updated":1500,"comments":['"$REVIEW_OVER"',{"body":"<!-- review:start --> Second review.","posted":3000}]')"
shep --once
check "a review started after the conversion to draft is a live one: no READY" lacks "224 READY"
fresh
world "$(draft 225 "$CI_GREEN" '"drafted":6000,"mergeable":"CONFLICTING","committed":1500,"updated":1500,"comments":['"$REVIEW_OVER"']')"
shep --once
check "back to draft, green but in conflict with main: no READY" lacks "225 READY"
fresh
world "$(draft 226 "$CI_GREEN" '"drafted":6000,"committed":1500,"updated":1500,"labels":["needs-agent"],"comments":['"$REVIEW_OVER"']')"
shep --once
check "back to draft with an agent on it (needs-agent): no READY" lacks "226 READY"
# Recreate the original sequence: a recorded review of a red head, a conversion
# to draft, and a new green head.
fresh
world '[{"n":227,"sha":"aaaa","labels":["hold"],"committed":7000,"updated":7000,"comments":[{"body":"<!-- review:start --> Review started.","posted":7200}],"contexts":'"$CI_RED"'}]'
loop 1
check "the review start is recorded" grep -q "^review-started:227 $((NOW - 7200))$" "$T/state"
world '[{"n":227,"sha":"aaaa","draft":true,"drafted":6000,"committed":7000,"updated":6000,"comments":[{"body":"<!-- review:start --> Review started.","posted":7200}],"contexts":'"$CI_RED"'}]'
loop 1
world '[{"n":227,"sha":"bbbb","draft":true,"drafted":6000,"committed":1500,"updated":1500,"comments":[{"body":"<!-- review:start --> Review started.","posted":7200}],"contexts":'"$CI_GREEN"'}]'
loop 1
check "loop: a recorded review start does not hide a green head after the conversion to draft" test "$(event_count 'READY 227 ')" == 1
loop 2
check "loop: the green draft is reported only once across polls and restarts" test "$(event_count 'READY 227 ')" == 1
# Legacy state stored when the watcher saw the marker; retain that evidence when
# the comment is missing and the watcher could have seen a still-live review.
fresh
printf 'reviewed:238 %s\nreviewed:239 %s\n' "$((NOW - 6500))" "$((NOW - 3000))" >"$T/state"
world '[{"n":238,"draft":true,"drafted":6000,"contexts":'"$CI_GREEN"'},
        {"n":239,"draft":true,"drafted":6000,"contexts":'"$CI_GREEN"'}]'
loop 1
check "legacy review state seen before conversion does not hide the draft" test "$(event_count 'READY 238 ')" == 1
check "legacy review state that could be live still suppresses READY" test "$(event_count 'READY 239 ')" == 0
# The first poll can see a marker only after the conversion. Record the comment
# time so it cannot become a live review when it falls out of the comment page.
fresh
world '[{"n":236,"sha":"aaaa","draft":true,"drafted":6000,"comments":[{"body":"<!-- review:start --> Review started.","posted":7200}],"contexts":'"$CI_RED"'}]'
loop 1
world '[{"n":236,"sha":"bbbb","draft":true,"drafted":6000,"more_comments":true,"comments":[{"body":"Older discussion.","posted":6100}],"contexts":'"$CI_GREEN"'}]'
loop 1
check "a start first seen after conversion stays over after it leaves the page" test "$(event_count 'READY 236 ')" == 1
fresh
world "$(draft 237 "$CI_GREEN" '"drafted":6000,"comments":[{"body":"<!-- review:start --> Review started.","posted":6000}]')"
shep --once
check "a review start in the conversion's second may be live: no READY" lacks "237 READY"
# The start comment left the page of comments read: the state is all that is left of it.
fresh
now_is $((1800000000 - 6500))   # the loop saw the start 700 s after it was posted, before the conversion
world '[{"n":228,"sha":"aaaa","comments":[{"body":"<!-- review:start --> Review started.","posted":700}],"committed":500,"updated":500,"contexts":'"$CI_RED"'}]'
loop 1
now_is 1800000000
world '[{"n":228,"sha":"bbbb","draft":true,"drafted":6000,"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
loop 1
check "loop: a review start that left the page, from before the conversion, is over" test "$(event_count 'READY 228 ')" == 1
fresh
now_is $((1800000000 - 2500))   # seen 500 s after it was posted, after the conversion
world '[{"n":229,"sha":"aaaa","draft":true,"drafted":3500,"comments":[{"body":"<!-- review:start --> Second review.","posted":500}],"committed":4000,"updated":4000,"contexts":'"$CI_RED"'}]'
loop 1
now_is 1800000000
world '[{"n":229,"sha":"bbbb","draft":true,"drafted":6000,"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
loop 1
check "loop: one that started after the conversion and left the page is still live" test "$(event_count 'READY 229 ')" == 0
# A second review, started after the conversion, is recorded again: the first one's record is older than it.
fresh
now_is $((1800000000 - 8000))
world '[{"n":234,"sha":"aaaa","comments":[{"body":"<!-- review:start --> Review started.","posted":100}],"committed":200,"updated":200,"contexts":'"$CI_RED"'}]'
loop 1
now_is $((1800000000 - 2500))
world '[{"n":234,"sha":"aaaa","draft":true,"drafted":3500,"comments":[{"body":"<!-- review:start --> Review started.","posted":5600},{"body":"<!-- review:start --> Second review.","posted":500}],"committed":4000,"updated":4000,"contexts":'"$CI_RED"'}]'
loop 1
now_is 1800000000
world '[{"n":234,"sha":"bbbb","draft":true,"drafted":6000,"committed":1500,"updated":1500,"contexts":'"$CI_GREEN"'}]'
loop 1
check "loop: a second review seen after the first one's record, then gone from the page, is live" test "$(event_count 'READY 234 ')" == 0
world '[{"n":234,"sha":"bbbb","draft":true,"drafted":6000,"committed":1500,"updated":1500,"comments":[{"body":"<!-- review:start --> Review started.","posted":8100}],"contexts":'"$CI_GREEN"'}]'
loop 1
check "an older visible start does not hide a recorded live review" test "$(event_count 'READY 234 ')" == 0
now_is $((NOW + 4 * 86400))
loop 1
check "pruning retains the recorded live review" test "$(event_count 'READY 234 ')" == 0
now_is 1800000000
# Older comments unread: the conversion shows whether a review start could be among them.
fresh
world "$(draft 230 "$CI_GREEN" '"drafted":6000,"more_comments":true,"committed":1500,"updated":1500,"comments":['"$REVIEW_OVER"']')"
shep --once
check "older comments unread, but the oldest one read predates the conversion: READY" has "230 READY draft is green"
fresh
world "$(draft 231 "$CI_GREEN" '"drafted":6000,"more_comments":true,"committed":1500,"updated":1500,"comments":[{"body":"later","posted":3000}]')"
shep --once
check "older comments unread that may be newer than the conversion: not READY" lacks "231 READY"
check "and WAITING says to check them" has "231 WAITING green draft; check older comments"
# Out of draft again: the old review is over too, and a new one is the session's to start.
fresh
world "$(green_pr 232 '"drafted":6000,"committed":1500,"updated":1500,"comments":[{"body":"<!-- review:start --> Review started.","posted":7200}]')"
shep --once
check "marked ready after the conversion, no new review yet: READY" has "232 READY green, out of draft, no reviewer"
fresh
world "$(green_pr 233 '"drafted":6000,"committed":1500,"updated":1500,"comments":['"$REVIEW_OVER"',{"body":"<!-- review:start --> Second review.","posted":3000}]')"
shep --once
check "marked ready with a new review started: no READY" lacks "233 READY"
fresh
world "$(green_pr 240 '"drafted":90,"committed":30,"updated":30,"labels":["hold"],"comments":[{"body":"<!-- review:start --> Second review.","posted":30}]')"
shep --once
check "a held PR out of draft with a live review stays quiet" last_is QUIET
for minutes in 45 100 119 120; do
    now_is $((1800000000 + minutes * 60))
    shep --once
    check "a held live review does not wake at $minutes quiet minutes (a review takes up to two hours)" last_is QUIET
done
now_is $((1800000000 + 121 * 60))
shep --once
check "after 120 quiet minutes the wake, said on the pass after the one that found it due" last_is "WAKE 240 (hold, no activity for 121 min)"
check "a held live review gets no GitHub writes" no_writes
check "the quiet wake is the only event for the held live review" lacks "240 READY"
check "each poll uses one open-list query for the held live review" test "$(cat "$FAKE_GH/graphql-count")" == 6
now_is 1800000000
fresh
world "$(draft 207 "$CI_GREEN" '"labels":["hold"],"more_comments":true')"
loop 2
check "an incomplete comment history wakes once for a manual check" test "$(event_count 'WAKE 207 ')" == 1
check "an incomplete comment history is never called READY" test "$(event_count 'READY 207 ')" == 0
fresh
world "$(green_pr 207 '"more_comments":true')"
loop 2
check "out of draft too: one WAKE to look at the older comments" test "$(event_count 'WAKE 207 ')" == 1
check "and no READY" test "$(event_count 'READY 207 ')" == 0
check "and nothing written" no_writes
now_is $((1800000000 + 4 * 86400))
loop 1
check "the older-comments wake survives normal state pruning" test "$(event_count 'WAKE 207 ')" == 1
now_is 1800000000

# A held pull request out of draft that waits for a reviewer too long wakes; a held
# conflict is the holder's.
fresh
at 0 "$(green_pr 210 '"labels":["hold"]')"
at 46 "$(green_pr 210 '"labels":["hold"]')"
check "nobody started on it for 46 minutes: due, said on the next pass" last_is QUIET
at 47 "$(green_pr 210 '"labels":["hold"]')"
check "nobody started on it for 47 minutes" last_is "WAKE 210 (hold, no activity for 47 min)"
fresh
world '[{"n":218,"labels":["hold"],"mergeable":"CONFLICTING"}]'
shep --once
check "a hold leaves a conflict to the holder" has "HELD 218 conflicts with main; the holder refreshes"
check "and writes nothing" no_writes
fresh
world '[{"n":219,"labels":["hold"]}]'
loop 1
world '[]'
looked 219 MERGED
loop 1
check "a pull request held is followed to its merge" events_are "MERGED 219"

fresh
world "$(green_pr 212)"
shep --once --dry-run
check "a dry run says READY" has "212 READY"
check "and writes nothing" no_writes

# The route: the architect when a changed file matches a row.
route_of() { # route_of <number> <path>... — a green draft with those files
    local number=$1
    shift
    fresh
    world "$(draft "$number" "$CI_GREEN")"
    described "$number" "" "" "$@"
    shep --once
}
route_of 220 Majik.Core/CardData/Records/a.tsv Majik.Core/Combat/CombatFlow.cs
check "a combat file: the architect" ready_has 220 "route architect (combat: Majik.Core/Combat/CombatFlow.cs)"
route_of 221 Majik.Core.Api/GameFacade.cs
check "the engine API: the architect" ready_has 221 "route architect (the engine API the client uses:"
route_samples=( Majik.Core/Stack/Stack.cs Majik.Core/Game/Casting/CastPipeline.cs Majik.Core/Rules/StateBasedActions.cs \
    Majik.Core/Effects/ReplacementBus.cs Majik.Core/Layers/LayerEngine.cs Majik.Core/Targeting/Target.cs \
    Majik.Core/Payments/Payment.cs Majik.Server/Matches/Match.cs Majik.Core/Zones/Zone.cs Majik.Core/StateMachine/GameStateType.cs \
    Majik.Core/CardData/Definitions/CardDefinition.cs Majik.Server/appsettings.json \
    Majik.Core/Players/Agents/PriorityAction.cs Majik.Core/Players/ControlPlayerRegistry.cs \
    Majik.Core/Abilities/ResolvingGame.cs Majik.Core/Events/GameEvent.cs \
    Majik.Core/CardData/PrintedCastCostParser.cs Majik.Core/CardText/NodeFamilyRegistry.cs)
# Each path gets its own PR in the same poll, so a failed route still names
# its file. The cases share the fixture setup and the watcher startup.
fresh
route_specs=
for i in "${!route_samples[@]}"; do
    route_specs+=${route_specs:+,}'{"n":'"$((2200 + i))"',"draft":true,"contexts":'"$CI_GREEN"'}'
done
world "[$route_specs]"
for i in "${!route_samples[@]}"; do
    described "$((2200 + i))" "" "" "${route_samples[i]}"
done
shep --once
for i in "${!route_samples[@]}"; do
    path=${route_samples[i]}
    check "architect: $path" ready_has "$((2200 + i))" "route architect ("
done
route_of 223 Majik.Core/CardData/Catalog/rows.tsv Majik.Core/CardText/Families/EquipFamily.cs \
    Majik.Core.Tests/Combat/CombatTests.cs Majik.Core/Combat/notes.tsv
check "cards, families, tests and tables: the reviewer" ready_has 223 "route reviewer"
# One GraphQL read includes readiness, changed files and the builder's evidence.
route_of 224 a.txt --more-files
check "files beyond the response route to the architect" ready_has 224 "route architect (more changed files"
check "READY uses only the open-list query" test "$(cat "$FAKE_GH/graphql-count")" == 1
shep --once
check "the next pass also uses one query" test "$(cat "$FAKE_GH/graphql-count")" == 2
check "the next pass does not repeat READY" lacks "224 READY"
route_of 225 RENAMED:a.txt
check "a rename may have moved an architect file" ready_has 225 "route architect (GitHub lists only the new path"
route_of 225
check "no readable files route to the architect" ready_has 225 "route architect (its files could not be read"
fresh
world "$(draft 227 "$CI_GREEN")"
SHEPHERD_ROUTES=$T/no-such-file shep --once
check "no routes file: route to the architect" ready_has 227 "route architect (the routes could not be read"
fresh
world "$(draft 227 "$CI_GREEN")"
printf '\n# no patterns\n' >"$T/empty-routes"
SHEPHERD_ROUTES=$T/empty-routes shep --once
check "empty routes file: route to the architect" ready_has 227 "route architect (the routes could not be read"
fresh
world "$(draft 228 "$CI_GREEN")"
shep --once --repo Majik-Gaming/majik.client
check "another repository has no routes" ready_has 228 "route architect (no routes for this repository"

# The builder's provider, and so the reviewer's.
built() { # built <body> <commit message> — the READY line of a draft said that way
    fresh
    world "$(draft 230 "$CI_GREEN")"
    described 230 "$1" "$2" README.md
    shep --once
}
built $'Closes x#1\r\n\r\nBuilt by: Codex\r\n\r\nGenerated with [Claude Code](https://claude.com/claude-code)' \
    $'Fix\n\nCo-Authored-By: Claude <noreply@anthropic.com>'
check "a plain Codex attribution takes precedence over a Claude footer and trailer" ready_has 230 "built by codex, review with claude"
built $'**Built by:** Codex\n\nGenerated with [Claude Code](https://claude.com/claude-code)' "Fix"
check "a bold Codex attribution takes precedence over a Claude footer" ready_has 230 "built by codex, review with claude"
built $'Built by: Claude\n\nGenerated with [Claude Code](https://claude.com/claude-code)' "Fix"
check "a Claude attribution names a Codex reviewer" ready_has 230 "built by claude, review with codex"
built "Generated with [Claude Code](https://claude.com/claude-code)" "Fix"
check "a Claude footer alone does not name the builder" ready_has 230 "built by unknown"
built "" $'Fix\n\nCo-authored-by: Codex <codex@openai.com>'
check "a commit co-author does not name the builder" ready_has 230 "built by unknown"
built "This was built by hand, like codex pages." $'Fix\n\nSigned-off-by: someone'
check "nothing that says: unknown, no reviewer named" ready_has 230 "built by unknown"
check "no provider is guessed" lacks "review with"

# ---- approved heads: the watcher enqueues them when they go green (majik.project#220) ---------------

# A reviewer's approval is a comment that starts with <!-- review:approved <40-hex head> -->.
APPROVAL_GREEN=${CI_GREEN%]}',["client-contract","COMPLETED","SUCCESS"]]'
sha_of() { printf '%040d' "$1"; }                 # the head a pull request has unless a test says otherwise
other_sha() { printf 'abc%037d' "$1"; }           # a head with another short name
approved_body() { printf '<!-- review:approved %s -->\\nApproved: nothing found.' "$1"; }
# apr <number> [more fields] — a held pull request out of draft, green, approved at its own head
apr() {
    local n=$1
    shift
    echo '[{"n":'"$n"',"labels":["hold"],"started":true,"committed":200000,"updated":600,"contexts":'"$APPROVAL_GREEN"',"comments":["'"$(approved_body "$(sha_of "$n")")"'"]'"${1:+,$1}"'}]'
}
merged_calls() { local n; n=$(grep -c '^pr merge' "$FAKE_GH/calls" 2>/dev/null || true); echo "${n:-0}"; }
no_merge() { [[ $(merged_calls) == 0 ]]; }
state_lacks() { [[ ! -e $T/state ]] || ! grep -q "$1" "$T/state"; }
only_merge_calls() { ! grep -qv '^pr merge' "$FAKE_GH/calls" 2>/dev/null; }
no_hold_delete() { ! grep -q 'DELETE .*labels/hold' "$FAKE_GH/calls" 2>/dev/null; }
MERGE_CALL=" -R Majik-Gaming/majik --squash --auto --match-head-commit"

# ---- a carried approval: the merge workflow's table merge of main (355385579) ----------------

# A repository of its own stands in for GitHub: a row table both sides changed (a text
# conflict the row driver resolves), a source file, and the files a merged main may not change.
CR=$T/carry-origin
TABLE=Majik.Core.Api.Tests/Definitions/replaced-factory-cards.txt
COUNTS=Majik.Core.Tests/Zones/zone-funnel-sites.tsv
VERDICTS=Majik.Core.Api.Tests/WholeCards/whole-card-no-line-game.tsv
FACTS=Majik.Core/CardData/Catalog/Facts
cg() { GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL=/dev/null GIT_AUTHOR_NAME=t GIT_AUTHOR_EMAIL=t@example.invalid \
    GIT_COMMITTER_NAME=t GIT_COMMITTER_EMAIL=t@example.invalid \
    GIT_AUTHOR_DATE="$((NOW - 150000)) +0000" GIT_COMMITTER_DATE="$((NOW - 150000)) +0000" git -C "$CR" "$@"; }
# put <path> <lines...> — writes a file of the fixture and stages it
put() { local path=$1; shift; mkdir -p "$CR/$(dirname "$path")"; printf '%s\n' "$@" >"$CR/$path"; cg add -- "$path"; }
# on <parent> <path> <lines...> — a commit on parent that writes the file; prints it
on() {
    local parent=$1
    shift
    cg checkout -q --detach "$parent"
    put "$@"
    cg commit -q -m c
    cg rev-parse HEAD
}
# rows <a> <b> — the tree the merge workflow makes of the two (with markers where it could not)
rows() {
    # shellcheck disable=SC2016  # git's shell expands these, not this one
    MAJIK_PYTHON=$PY MAJIK_ROWS=$repo/scripts/merge-rows.py cg -c merge.majik-rows.driver='"$MAJIK_PYTHON" -I "$MAJIK_ROWS" %O %A %B %P' \
        merge-tree --write-tree --no-messages "$1" "$2" | head -1
}
# merge_of <tree> <first parent> <second parent> [<more>] — a merge commit; prints it
merge_of() { cg commit-tree "$1" -p "$2" -p "$3" -m "Merge branch 'main'${4-}"; }
keep() { cg update-ref "refs/heads/keep-$1" "$1"; }

git init -q -b main "$CR"
git -C "$CR" config core.autocrlf false
git -C "$CR" config uploadpack.allowAnySHA1InWant true
put .gitattributes '* text=auto eol=lf' "$TABLE merge=majik-rows" "$COUNTS merge=majik-rows" "$VERDICTS merge=majik-rows" "$FACTS/*.tsv text eol=lf"
put "$TABLE" alpha mike zulu
put "$COUNTS" $'S\ta.cs\t5' $'S\tb.cs\t5'
put "$VERDICTS" a b c d e f g h
put src/Code.cs one
put "$FACTS/family-draw.tsv" x
cg commit -q -m base
BASE=$(cg rev-parse HEAD)
APPROVED=$(on "$BASE" "$TABLE" alpha bravo mike zulu)
MAIN=$(on "$BASE" "$TABLE" alpha charlie mike zulu)
GOOD_TREE=$(rows "$APPROVED" "$MAIN")
GOOD=$(merge_of "$GOOD_TREE" "$APPROVED" "$MAIN")

# The ways a head is not that merge.
PERSON=$(on "$GOOD" src/Code.cs two)                                   # a commit on top of it
TWICE_MAIN=$(on "$MAIN" "$TABLE" alpha charlie delta mike zulu)
TWICE=$(merge_of "$(rows "$GOOD" "$TWICE_MAIN")" "$GOOD" "$TWICE_MAIN")  # the workflow twice
SWAPPED=$(merge_of "$GOOD_TREE" "$MAIN" "$APPROVED")
OFF_MAIN=$(on "$BASE" "$TABLE" alpha echo mike zulu)                   # no commit of main
FOREIGN=$(merge_of "$(rows "$APPROVED" "$OFF_MAIN")" "$APPROVED" "$OFF_MAIN")
cg checkout -q --detach "$GOOD"
put src/Code.cs slipped-in
AMENDED=$(merge_of "$(cg write-tree)" "$APPROVED" "$MAIN")
APPROVED_SRC=$(on "$APPROVED" src/Code.cs ours)
MAIN_SRC=$(on "$MAIN" src/Code.cs theirs)
SOURCE=$(merge_of "$(rows "$APPROVED_SRC" "$MAIN_SRC")" "$APPROVED_SRC" "$MAIN_SRC")
CLEAN_MAIN=$(on "$BASE" src/Code.cs theirs)
CLEAN=$(merge_of "$(rows "$APPROVED" "$CLEAN_MAIN")" "$APPROVED" "$CLEAN_MAIN")
APPROVED_FACT=$(on "$APPROVED" "$FACTS/family-draw.tsv" ours)
MAIN_FACT=$(on "$MAIN" "$FACTS/partition-draw--0a.tsv" theirs)
FACTS_HEAD=$(merge_of "$(rows "$APPROVED_FACT" "$MAIN_FACT")" "$APPROVED_FACT" "$MAIN_FACT")
# Two different partition files of one family: no file is on both sides, the family is.
APPROVED_PART=$(on "$APPROVED" "$FACTS/partition-draw--0b.tsv" ours)
PARTS_HEAD=$(merge_of "$(rows "$APPROVED_PART" "$MAIN_FACT")" "$APPROVED_PART" "$MAIN_FACT")
# One row changed on both sides, beside the table that merges by row: a count the driver
# would settle at the lower one, the same row removed twice, one card added at two places
# (clean as text, so git keeps both).
TWICE_WHAT=("one count lowered by both" "one row removed by both" "one card added by both")
TWICE_HEADS=() TWICE_APPROVED=() TWICE_MAINS=()
both_rows() { # both_rows <approved> <main> — two commits that changed one row, and their merge
    TWICE_APPROVED+=("$1")
    TWICE_MAINS+=("$2")
    TWICE_HEADS+=("$(merge_of "$(rows "$1" "$2")" "$1" "$2")")
}
both_rows "$(on "$APPROVED" "$COUNTS" $'S\ta.cs\t3' $'S\tb.cs\t5')" "$(on "$MAIN" "$COUNTS" $'S\ta.cs\t4' $'S\tb.cs\t5')"
both_rows "$(on "$APPROVED" "$COUNTS" $'S\tb.cs\t5')" "$(on "$MAIN" "$COUNTS" $'S\tb.cs\t5')"
both_rows "$(on "$APPROVED" "$VERDICTS" $'New\t1' a b c d e f g h)" "$(on "$MAIN" "$VERDICTS" a b c d e f g h $'New\t2')"
SOURCE_NAME=$'src/\u65e5.cs'
APPROVED_NAME=$(on "$APPROVED" "$SOURCE_NAME" ours)
MAIN_NAME=$(on "$MAIN" "$SOURCE_NAME" theirs)
NAME_HEAD=$(merge_of "$(rows "$APPROVED_NAME" "$MAIN_NAME")" "$APPROVED_NAME" "$MAIN_NAME")
GUARDED_FILES=(scripts/merge-rows.py scripts/card_records.py scripts/generated-tables.tsv .github/workflows/merge-rows.yml
    tools/merge-rows-branches.py tools/pr-refresh.sh tools/pr-shepherd.sh tools/pr-shepherd-carry.py src/.gitattributes)
GUARDED_HEADS=() GUARDED_MAINS=()
for path in "${GUARDED_FILES[@]}"; do
    m=$(on "$MAIN" "$path" changed)
    GUARDED_MAINS+=("$m")
    GUARDED_HEADS+=("$(merge_of "$(rows "$APPROVED" "$m")" "$APPROVED" "$m")")
done
# main is one commit over every main the merges took (but not the foreign one).
parents=(-p "$MAIN")
for m in "$TWICE_MAIN" "$MAIN_SRC" "$CLEAN_MAIN" "$MAIN_FACT" "$MAIN_NAME" "${TWICE_MAINS[@]}" "${GUARDED_MAINS[@]}"; do parents+=(-p "$m"); done
cg update-ref refs/heads/main "$(cg commit-tree "$MAIN^{tree}" "${parents[@]}" -m tip)"
for c in "$GOOD" "$PERSON" "$TWICE" "$SWAPPED" "$FOREIGN" "$AMENDED" "$SOURCE" "$CLEAN" "$FACTS_HEAD" "$PARTS_HEAD" "$NAME_HEAD" "${TWICE_HEADS[@]}" "${GUARDED_HEADS[@]}"; do keep "$c"; done
# Borrow from the fixture instead of traversing the real engine's object
# store on every fetch. The proof still exercises fetch and recomputes the merge.
export SHEPHERD_CARRY_URL=$CR SHEPHERD_CARRY_ALTERNATE="$CR/.git/objects"

BOT_LOGIN='github-actions[bot]'
# crr <head> <approved> [more fields; a later one wins] — out of draft, held, green, approved
# at <approved>, dropped from the queue on a conflict, and then pushed by the workflow.
crr() {
    echo '[{"n":401,"labels":["hold"],"started":true,"sha":"'"$1"'","committed":90000,"updated":600,"by":"'"$BOT_LOGIN"'","event":["REMOVED","merge_conflict",95000],"contexts":'"$APPROVAL_GREEN"',"comments":["'"$(approved_body "$2")"'"]'"${3:+,$3}"'}]'
}
# refused_carry <what> <reason> <head> [approved] [more fields]
refused_carry() {
    fresh
    world "$(crr "$3" "${4:-$APPROVED}" "${5-}")"
    loop 1
    check "$1: not enqueued" no_merge
    check "$1: and no comment" uncalled "issues/401/comments"
    [[ -z $2 ]] || check "$1: NOT-ENQUEUED says why" grep -qF -- "$2" "$T/dir/events"
}

fresh
# The second pass finds it queued.
world "$(crr "$GOOD" "$APPROVED" '"event":["ADDED"],"queue":true')"
cp "$FAKE_GH/graphql.json" "$T/queued.json"
echo "cp '$T/queued.json' '$FAKE_GH/graphql.json'" >"$FAKE_GH/on-sleep/1"
world "$(crr "$GOOD" "$APPROVED")"
loop 2
check "carried: the workflow's table merge is ENQUEUED, pinned to the new head" called "pr merge 401$MERGE_CALL $GOOD"
check "carried: once over two passes" test "$(merged_calls) $(count_calls issues/401/comments)" == "1 1"
check "carried: the comment names both heads and main's commit" grep -qE "issues/401/comments .*$APPROVED.*$GOOD.*$MAIN" "$FAKE_GH/calls"
check "carried: the comment is no approval record and no review start" test "$(grep -cE 'review:(approved|start)' "$FAKE_GH/calls")" == 0
check "carried: written before the merge call" test "$(grep -nE '^(pr merge|POST .*issues/401/comments)' "$FAKE_GH/calls" | head -1 | grep -c comments)" == 1
check "carried: the ENQUEUED event says so" events_are "ENQUEUED 401 approved head ${APPROVED:0:7} carried to ${GOOD:0:7} (table merge of main ${MAIN:0:7}) is green: enqueued, hold removed"
check "carried: no held-head wake" test "$(event_count 'WAKE ')" == 0
check "the poll reads who GitHub says made the head" grep -qF 'author { user { login } } committer { user { login } }' "$FAKE_GH/queries"
check "and every event that cancels, with the removal reason" grep -qF 'on RemovedFromMergeQueueEvent { createdAt reason }' "$FAKE_GH/queries"

# As it goes live: the approved head was enqueued, and its hold removed, before the drop.
fresh
echo "enqueued:401:$APPROVED $((NOW - 96000))" >"$T/state"
world "$(crr "$GOOD" "$APPROVED" '"labels":[]')"
loop 1
check "carried without a hold: enqueued and said once" test "$(merged_calls) $(count_calls issues/401/comments) $(event_count 'ENQUEUED ')" == "1 1 1"
check "carried without a hold: no label is touched" uncalled "labels"

fresh
world "$(crr "$GOOD" "$APPROVED")"
shep --once --dry-run
check "dry run: says it would enqueue the carried head" has "401 ENQUEUED approved head ${APPROVED:0:7} carried to ${GOOD:0:7}"
check "dry run: no merge call" no_merge
check "dry run: no comment and no label" uncalled "issues/401"

fresh
world "$(crr "$GOOD" "$APPROVED" '"comments":["'"$(approved_body "$APPROVED")"'",["<!-- pr-shepherd:carried:'"$GOOD"' -->",80000]]')"
loop 1
check "the comment is there already: enqueued, not written again" test "$(merged_calls) $(count_calls issues/401/comments)" == "1 0"

for fake in '{"body":"<!-- pr-shepherd:carried:'"$GOOD"' -->","assoc":"NONE"}' '["<!-- pr-shepherd:carried:'"$GOOD"' -->",80000,70000]' '"quoted: <!-- pr-shepherd:carried:'"$GOOD"' -->"'; do
    fresh
    world "$(crr "$GOOD" "$APPROVED" '"comments":["'"$(approved_body "$APPROVED")"'",'"$fake"']')"
    loop 1
    check "a comment that imitates it does not stand in for it: written ($fake)" test "$(merged_calls) $(count_calls issues/401/comments)" == "1 1"
done

fresh
world "$(crr "$GOOD" "$APPROVED")"
echo "repos/Majik-Gaming/majik/issues/401/comments" >"$FAKE_GH/fail-path"
echo 'HTTP 502' >"$FAKE_GH/fail-message"
loop 1
check "the comment cannot be written: nothing is enqueued" no_merge

# The account: an extra condition. The content here is right.
refused_carry "forged author: the bot's name, a person's account" "a push followed it" "$GOOD" "$APPROVED" '"by":"someone"'
refused_carry "a person as committer" "a push followed it" "$GOOD" "$APPROVED" '"committed_by":"someone"'
refused_carry "no account at all" "a push followed it" "$GOOD" "$APPROVED" '"by":null'
# The content: the account here is the bot's.
refused_carry "a commit on top of the merge" "not a merge of two commits" "$PERSON"
refused_carry "a second merge in a row" "not the first parent" "$TWICE"
refused_carry "parents swapped" "not the first parent" "$SWAPPED"
refused_carry "second parent not on main" "is not a commit of main" "$FOREIGN"
refused_carry "an amended tree" "another tree than the head has" "$AMENDED"
refused_carry "a conflict outside the tables" "conflicts outside the generated tables: src/Code.cs" "$SOURCE" "$APPROVED_SRC"
refused_carry "a merge without a conflict" "merge without a conflict" "$CLEAN"
refused_carry "catalog facts of one family on both sides" "catalog facts of draw" "$FACTS_HEAD" "$APPROVED_FACT"
refused_carry "different partition files of one family on both sides" "catalog facts of draw" "$PARTS_HEAD" "$APPROVED_PART"
for i in "${!TWICE_HEADS[@]}"; do
    refused_carry "${TWICE_WHAT[i]}" "both sides changed one row" "${TWICE_HEADS[i]}" "${TWICE_APPROVED[i]}"
done
refused_carry "a path no Windows code page holds" "conflicts outside the generated tables: src/" "$NAME_HEAD" "$APPROVED_NAME"
for i in "${!GUARDED_FILES[@]}"; do
    refused_carry "main changed ${GUARDED_FILES[i]}" "the main it merged changes ${GUARDED_FILES[i]}" "${GUARDED_HEADS[i]}"
done
export SHEPHERD_CARRY_URL=$T/no-such-repository
refused_carry "the fetch fails" "git fetch failed" "$GOOD"
export SHEPHERD_CARRY_URL=$CR
refused_carry "a head that cannot be fetched" "git fetch failed" "$(other_sha 9 | tr -c '0-9a-f' 0 | head -c 40)"

# A server that takes the call and says nothing: the time limit holds although git's own
# child still waits.
"$PY" - "$here/pr-shepherd-carry.py" "$T/silent" >"$T/silent.txt" 2>&1 <<'PY'
import socket, subprocess, sys, time
server = socket.create_server(('127.0.0.1', 0))
began = time.time()
done = subprocess.run([sys.executable, '-I', sys.argv[1], '--url', 'http://127.0.0.1:%d/x.git' % server.getsockname()[1],
                       '--dir', sys.argv[2], '--approved', 'a' * 40, '--head', 'b' * 40, '--fetch-timeout', '2'],
                      capture_output=True, text=True, timeout=45)
print(done.returncode, 'in time' if time.time() - began < 40 else 'late', done.stdout)
PY
check "a fetch that hangs ends at its time limit, and is a no" grep -q '^1 in time NO git fetch could not run (TimeoutExpired)' "$T/silent.txt"

# An error in the proof is a no for that pull request; the pass goes on to the others.
fresh
both=$(crr "$GOOD" "$APPROVED" '"since":[["ReopenedEvent",96000]]')
other=$(apr 402)
world "${both%]},${other#[}"
"$PY" - "$FAKE_GH/graphql.json" <<'PY'
import json, sys
with open(sys.argv[1], encoding='utf-8') as f:
    answer = json.load(f)
del answer['data']['repository']['pullRequests']['nodes'][0]['since']['nodes'][0]['createdAt']
with open(sys.argv[1], 'w', encoding='utf-8') as f:
    json.dump(answer, f)
PY
loop 1
check "an error in the proof: a no that says so" grep -qF "NOT-ENQUEUED 401" "$T/dir/events"
check "an error in the proof: the kind of error" grep -qF "the proof failed: KeyError" "$T/dir/events"
check "an error in the proof: the other pull request of the pass is enqueued" called "pr merge 402$MERGE_CALL"
check "an error in the proof: only that one" test "$(merged_calls)" == 1

# Everything an enqueue needs today.
refused_carry "an edited approval" "" "$GOOD" "$APPROVED" '"comments":[["'"$(approved_body "$APPROVED")"'",100000,99000]]'
refused_carry "an approval older than the approved commit" "predates the commit it names" "$GOOD" "$APPROVED" '"started":false,"labelled":[["hold",170000]],"comments":[["<!-- review:start -->",170000],["'"$(approved_body "$APPROVED")"'",160000]]'
refused_carry "a hold put on after the approval" "hold was put on after the approval" "$GOOD" "$APPROVED" '"labelled":[["hold",93000]]'
refused_carry "a new review start" "" "$GOOD" "$APPROVED" '"comments":["'"$(approved_body "$APPROVED")"'",["<!-- review:start -->",91000]]'
refused_carry "a new review start, edited since" "a review started after the approval" "$GOOD" "$APPROVED" '"comments":["'"$(approved_body "$APPROVED")"'",["<!-- review:start -->",91000,90500]]'
refused_carry "a force push since the approval" "queue conflict removal" "$GOOD" "$APPROVED" '"since":[["HeadRefForcePushedEvent",96000],["RemovedFromMergeQueueEvent",95000,"merge_conflict"]]'
refused_carry "a ready event alone since the approval" "queue conflict removal" "$GOOD" "$APPROVED" '"since":[["ReadyForReviewEvent",96000]]'
refused_carry "a removal for failed checks" "queue conflict removal" "$GOOD" "$APPROVED" '"event":["REMOVED","failed_checks",95000]'
refused_carry "two conflict removals" "queue conflict removal" "$GOOD" "$APPROVED" '"since":[["RemovedFromMergeQueueEvent",97000,"merge_conflict"],["RemovedFromMergeQueueEvent",95000,"merge_conflict"]]'
refused_carry "a removal after the merge" "queue conflict removal" "$GOOD" "$APPROVED" '"event":["REMOVED","merge_conflict",80000]'
refused_carry "events cut off" "not all read" "$GOOD" "$APPROVED" '"since":[["ReopenedEvent",99000],["ReopenedEvent",99000],["ReopenedEvent",99000],["ReopenedEvent",99000],["ReopenedEvent",99000],["ReopenedEvent",99000],["ReopenedEvent",99000],["ReopenedEvent",99000],["ReopenedEvent",99000],["ReopenedEvent",99000]]'
refused_carry "events not answered" "not all read" "$GOOD" "$APPROVED" '"since":null'
refused_carry "red checks on the new head" "checks failed on the approved head: core-tests (engine)" "$GOOD" "$APPROVED" \
    '"contexts":[["dco","COMPLETED","SUCCESS"],["core-tests (engine)","COMPLETED","FAILURE"],["build-test","COMPLETED","SUCCESS"],["client-contract","COMPLETED","SUCCESS"]]'
refused_carry "conflicting again" "a push followed it" "$GOOD" "$APPROVED" '"mergeable":"CONFLICTING"'
refused_carry "needs-agent" "a push followed it" "$GOOD" "$APPROVED" '"labels":["hold","needs-agent"]'

# Waits, not decisions: nothing is said of a proved head while its checks run.
# The first pass sees the approved head held and queued, the second the workflow's head.
for wait in 'checks running|"contexts":'"$CI_RUNNING" 'mergeability unknown|"mergeable":"UNKNOWN"'; do
    what=${wait%%|*} wait=${wait#*|}
    fresh
    world "$(crr "$APPROVED" "$APPROVED" '"by":"someone","event":["ADDED"],"queue":true,"contexts":'"$CI_RUNNING")"
    printf '%s' "$(crr "$GOOD" "$APPROVED" "$wait")" | "$PY" "$T/world.py" "$NOW" "$(printf 'b%.0s' {1..40})" >"$T/next.json"
    echo "cp '$T/next.json' '$FAKE_GH/graphql.json'" >"$FAKE_GH/on-sleep/1"
    loop 2
    check "$what: not enqueued" no_merge
    check "$what: no NOT-ENQUEUED and no held-head wake" test "$(event_count 'NOT-ENQUEUED ') $(event_count 'WAKE 401 held head')" == "0 0"
done
unset SHEPHERD_CARRY_URL

# Approval, then green: enqueued once, with the head named, and the hold removed.
fresh
world "$(apr 301)"
shep --once
check "an approved green head is ENQUEUED" has "301 ENQUEUED approved head 0000000 is green and mergeable"
check "through the queue and no other way, naming the head" called "pr merge 301$MERGE_CALL $(sha_of 301)"
check "the hold is removed afterwards" called "DELETE repos/Majik-Gaming/majik/issues/301/labels/hold"
check "exactly one merge call" test "$(merged_calls)" == 1
check "no label, no comment" uncalled "issues/301/comments"
check "one GraphQL call and the same 90 s rule" test "$(cat "$FAKE_GH/graphql-count")" == 1
check "the poll reads the comment's author association and time" grep -q 'authorAssociation' "$FAKE_GH/queries"
check "the poll distinguishes same-second label changes" grep -qF 'on LabeledEvent { id createdAt label { name } }' "$FAKE_GH/queries"
check "the events that cancel an approval" grep -q 'REOPENED_EVENT' "$FAKE_GH/queries"
check "and when labels were put on" grep -qF 'labelled: timelineItems(last: 20, itemTypes: [LABELED_EVENT])' "$FAKE_GH/queries"
check "approved, green and enqueued is QUIET (no agent to wake)" test "${OUT##*$'\n'}" == QUIET
shep --once
check "a second pass for the same head enqueues nothing again" test "$(merged_calls)" == 1
check "and does not remove the hold again" test "$(count_calls 'DELETE')" == 1

fresh
world "$(apr 302 '"labels":["needs-agent"],"more_labels":true')"
loop 2
check "an approval gives one incomplete-label explanation with needs-agent visible" test "$(event_count 'NOT-ENQUEUED 302 incomplete label list')" == 1
check "an approval's evidence diagnostic replaces the generic review warning" test "$(event_count 'WAKE 302 .*some labels were not read')" == 0
check "the partial approval makes no writes" no_writes

# No hold on it: still enqueued, and no label is touched.
fresh
world "$(apr 302 '"labels":[]')"
shep --once
check "an approved green head without hold is ENQUEUED" has "302 ENQUEUED"
check "and no hold is removed" no_hold_delete
check "the merge is the only write" only_merge_calls

# The loop says it in an event, once for the head, in a dry loop too.
fresh
world "$(apr 303)"
loop 2
check "the loop writes one ENQUEUED event" events_are "ENQUEUED 303 approved head 0000000 is green: enqueued, hold removed"
check "and merges once" test "$(merged_calls)" == 1
fresh
world "$(apr 303 '"labels":[]')"
loop 1
check "without a hold the event does not mention one" events_are "ENQUEUED 303 approved head 0000000 is green: enqueued"
fresh
world "$(apr 303)"
loop 2 --dry-run
check "a dry loop says it would, once" test "$(grep -c ' ENQUEUED 303 ' <<<"$OUT")" == 1
check "a dry run merges nothing and removes nothing" test ! -s "$FAKE_GH/calls"
check "a dry run records nothing" test ! -e "$T/state" -a ! -e "$T/dir/events"

# Approval, then a push by somebody else: the approval names another head.
fresh
world "$(apr 304 '"sha":"'"$(other_sha 1)"'"')"
shep --once
check "a push after the approval cancels it" no_merge
check "and says why, naming both heads" has "304 NOT-ENQUEUED the approval names 0000000, the head is abc0000: a push followed it"
check "the hold stays" no_hold_delete
fresh
world "$(apr 304 '"sha":"'"$(other_sha 1)"'"')"
loop 3
check "one event for the head, however many passes" events_are "NOT-ENQUEUED 304 the approval names 0000000, the head is abc0000: a push followed it; it needs a new review"
check "and nothing written" no_merge
# a new push gets its own event; approving that head then enqueues it
world "$(apr 304 '"sha":"'"$(other_sha 2)"'"')"
loop 1
check "a second new head is another event" test "$(event_count 'NOT-ENQUEUED 304 ')" == 2
world '[{"n":304,"labels":["hold"],"started":true,"committed":200000,"updated":600,"sha":"'"$(other_sha 2)"'","contexts":'"$APPROVAL_GREEN"',"comments":["'"$(approved_body "$(sha_of 304)")"'","'"$(approved_body "$(other_sha 2)")"'"]}]'
loop 1
check "an approval of the new head, beside the old one, enqueues it" called "pr merge 304$MERGE_CALL $(other_sha 2)"

# Approval of an older head only, from a pull request never approved at this head.
fresh
world '[{"n":305,"labels":["hold"],"started":true,"committed":200000,"updated":600,"sha":"'"$(other_sha 5)"'","contexts":'"$APPROVAL_GREEN"',"comments":["'"$(approved_body "$(sha_of 305)")"'"]}]'
shep --once
check "an approval of an older head enqueues nothing" no_merge
check "and names the reason" has "305 NOT-ENQUEUED the approval names 0000000, the head is abc0000"

# Red CI on the approved head: back to its builder or reviewer.
fresh
world "$(apr 306 '"contexts":'"$CI_RED")"
shep --once
check "red checks on the approved head: no enqueue" no_merge
check "the reason names the failed checks" has "306 NOT-ENQUEUED checks failed on the approved head: bot-server-gate (gate), core-tests (engine), security/snyk"
check "the hold stays" no_hold_delete
fresh
world "$(apr 306 '"contexts":'"$CI_RED")"
loop 3
check "one event for the red head" test "$(event_count 'NOT-ENQUEUED 306 ')" == 1
world "$(apr 306)"
loop 1
check "the same head green after a re-run is enqueued" called "pr merge 306$MERGE_CALL $(sha_of 306)"
# client-contract red alone is red too
fresh
world "$(apr 306 '"contexts":'"${APPROVAL_GREEN%]},[\"client-contract\",\"COMPLETED\",\"FAILURE\"]]")"
shep --once
check "a red client-contract on the approved head is not enqueued" no_merge
check "and named" has "306 NOT-ENQUEUED checks failed on the approved head: client-contract"

# A dispatched run of remote-tests.yml is no check of the head, however it ended.
remote_path=/o/r/actions/workflows/remote-tests.yml
# remote <status,conclusion> [workflow path] [event]
remote() { echo "\"ci_runs\":[[9,\"FAILURE\",0,[[\"test (0, Majik.Core.Tests)\",$1]],\"Remote tests\",\"${2:-$remote_path}\",\"${3:-workflow_dispatch}\"]]"; }
for ended in '"COMPLETED","FAILURE"' '"COMPLETED","CANCELLED"' '"IN_PROGRESS",""'; do
    fresh
    world "$(apr 307 "$(remote "$ended")")"
    shep --once
    check "a remote test job ($ended) does not hold the approved head" called "pr merge 307$MERGE_CALL $(sha_of 307)"
done
failed='"COMPLETED","FAILURE"'
fresh
world "$(apr 308 "$(remote "$failed" /o/r/actions/workflows/other.yml)")"
shep --once
check "another workflow named Remote tests still holds the approved head" no_merge
fresh
world "$(apr 309 "$(remote "$failed" "$remote_path" pull_request)")"
shep --once
check "a run of remote-tests.yml that was not dispatched still holds it" no_merge
fresh
world "$(apr 310 "$(remote '"COMPLETED","SUCCESS"'),\"contexts\":[[\"build-test\",\"COMPLETED\",\"FAILURE\"],[\"dco\",\"COMPLETED\",\"SUCCESS\"]]")"
shep --once
check "a green remote job does not hide a red required check" no_merge

# Running, missing or unreadable checks are waits, not decisions: no merge, no event.
for ctx in "$CI_RUNNING" '[]' "$CI_NO_BUILD_TEST" "$SIDE_ONLY"; do
    fresh
    world "$(apr 307 '"contexts":'"$ctx"',"comments":[["'"$(approved_body "$(sha_of 307)")"'",3600,3600]]')"
    loop 2
    check "checks not finished ($ctx): nothing enqueued" no_merge
    check "and no event" test -z "$(events)"
done
fresh
world "$(apr 307 '"more_checks":true')"
loop 1
check "more checks than the poll reads: unknown, so no enqueue" no_merge
fresh
world "$(apr 307 '"check_sha":"'"$(sha_of 1)"'"')"
loop 1
check "checks of another commit than the head: unknown, so no enqueue" no_merge

# Mergeability unknown: wait; the next pass with an answer enqueues.
fresh
world "$(apr 308 '"mergeable":"UNKNOWN","mss":"UNKNOWN"')"
shep --once
check "mergeability unknown: nothing enqueued" no_merge
check "and no decision is recorded" state_lacks 'approval'
world "$(apr 308)"
shep --once
check "once GitHub says MERGEABLE it is enqueued" called "pr merge 308$MERGE_CALL $(sha_of 308)"
# a conflict is a decision
fresh
world "$(apr 308 '"mergeable":"CONFLICTING","mss":"DIRTY"')"
shep --once
check "a conflict with main: no enqueue" no_merge
check "named" has "308 NOT-ENQUEUED conflicts with main"

# A draft is never enqueued, approved or not.
fresh
world "$(apr 309 '"draft":true')"
shep --once
check "an approved draft is not enqueued" no_merge
check "and named" has "309 NOT-ENQUEUED a draft is never enqueued"
check "its hold is not touched" no_hold_delete

# Approval recorded twice: one enqueue, one event.
fresh
world '[{"n":310,"labels":["hold"],"started":true,"committed":200000,"updated":600,"contexts":'"$APPROVAL_GREEN"',"comments":["'"$(approved_body "$(sha_of 310)")"'",["'"$(approved_body "$(sha_of 310)")"'",300,300]]}]'
loop 3
check "the approval posted twice enqueues once" test "$(merged_calls)" == 1
check "with one event" events_are "ENQUEUED 310 approved head 0000000 is green: enqueued, hold removed"

# Not an approval: another author, a prefix, a quotation, a comment not at the start.
for body in '<!-- review:approved '"$(sha_of 311 | head -c 12)"' -->' 'I approve <!-- review:approved '"$(sha_of 311)"' -->' '> <!-- review:approved '"$(sha_of 311)"' -->' '<!-- review:approved -->' 'Approved '"$(sha_of 311)" '<!-- review:start --> Review started.'; do
    fresh
    world '[{"n":311,"labels":["hold"],"started":true,"committed":200000,"updated":600,"contexts":'"$APPROVAL_GREEN"',"comments":["'"${body//\"/}"'"]}]'
    shep --once
    check "not a record of approval: ${body:0:50}" no_merge
    check "and no event: ${body:0:50}" lacks "NOT-ENQUEUED"
done
for assoc in NONE FIRST_TIME_CONTRIBUTOR CONTRIBUTOR MANNEQUIN ''; do
    fresh
    world '[{"n":312,"labels":["hold"],"started":true,"committed":200000,"updated":600,"contexts":'"$APPROVAL_GREEN"',"comments":[{"body":"'"$(approved_body "$(sha_of 312)")"'","assoc":"'"$assoc"'"}]}]'
    shep --once
    check "an approval by a commenter who is not a collaborator ($assoc) counts for nothing" no_merge
done
for assoc in OWNER MEMBER COLLABORATOR; do
    fresh
    world '[{"n":312,"labels":["hold"],"started":true,"committed":200000,"updated":600,"contexts":'"$APPROVAL_GREEN"',"comments":[{"body":"'"$(approved_body "$(sha_of 312)")"'","assoc":"'"$assoc"'"}]}]'
    shep --once
    check "an approval by $assoc counts" called "pr merge 312"
done
fresh
world '[{"n":313,"labels":["hold"],"started":true,"committed":200000,"updated":600,"contexts":'"$APPROVAL_GREEN"',"comments":["'"$(approved_body "$(sha_of 313 | tr 0-9 A-J)")"'"]}]'
shep --once
check "no approval is read from a head of other letters" no_merge
fresh
world "$(apr 314 '"sha":"'"$(other_sha 314)"'","comments":["'"$(approved_body "$(other_sha 314 | tr a-f A-F)")"'"]')"
shep --once
check "upper-case hex of the same head is the same head" called "pr merge 314"

# A verdict is prose on subsequent lines. Code samples and ambiguous records are inert.
marker="<!-- review:approved $(sha_of 314) -->"
for body in "    $marker" '```\n'"$marker"'\n```' "$marker trailing text" "$marker\n<!-- review:approved $(other_sha 1) -->"; do
    fresh
    world "$(apr 314 '"comments":["'"$body"'"]')"
    shep --once
    check "no approval from code or an ambiguous marker ($body)" no_merge
done
fresh
world "$(apr 314 '"comments":[["'"$marker"'",400,100]]')"
shep --once
check "editing a comment cannot grant approval" no_merge
fresh
world "$(apr 314 '"body":"'"$marker"'","comments":[]')"
shep --once
check "the pull request body cannot grant approval" no_merge
fresh
world "$(apr 314 '"comments":["'"$marker"'","'"$(approved_body "$(other_sha 1)")"'"]')"
shep --once
check "a superseded approval cannot be reused" no_merge
for more in '"started":false' '"starter":"someone-else"' '"fork":true' '"base":"release"' '"enabled":false' '"more_labels":true' '"force":50' '"committed":10' '"event":["REMOVED","manual",100000]'; do
    fresh
    world "$(apr 314 "$more")"
    shep --once
    check "refuses unsafe approval ($more)" no_merge
    check "reports why ($more)" has "314 NOT-ENQUEUED"
    check "keeps hold ($more)" no_hold_delete
done
fresh
world "$(apr 314)"
shep --once --repo Other/Repo
check "another repository is never auto-enqueued" no_merge
fresh
world "$(apr 314 '"more_comments":true,"comments":[]')"
loop 2
check "an approval outside the window is never assumed" no_merge
check "truncated comments, even with a review start, reported once" test "$(event_count 'NOT-ENQUEUED 314 ')" == 1
fresh
world "$(apr 314 '"contexts":'"$CI_GREEN")"
shep --once
check "wait for client-contract to appear" no_merge
for result in SKIPPED NEUTRAL; do
    fresh
    world "$(apr 314 '"contexts":[["build-test","COMPLETED","SUCCESS"],["dco","COMPLETED","'"$result"'"],["client-contract","COMPLETED","SUCCESS"]]')"
    shep --once
    check "required checks must succeed ($result)" no_merge
done
fresh
world "$(apr 314 '"contexts":'"${APPROVAL_GREEN%]},[\"build-test\",\"IN_PROGRESS\",null]]")"
shep --once
check "a re-run alongside a success blocks enqueue" no_merge
fresh
world "$(apr 314 '"contexts":'"${APPROVAL_GREEN%]},[\"side\",\"COMPLETED\",\"NEUTRAL\"]]")"
shep --once
check "neutral and skipped side checks are green" called "pr merge 314"
fresh
world "$(apr 314 '"contexts":'"${APPROVAL_GREEN%]},[\"side\",\"COMPLETED\",\"CANCELLED\"]]")"
shep --once
check "a cancelled check needs attention" has "314 NOT-ENQUEUED"
check "a cancelled check blocks enqueue" no_merge

# Somebody has it, it is queued or it asked for auto-merge already: nothing to do, and hold is not removed.
for more in '"auto":true' '"queue":true,"event":["ADDED"]' '"queue":true,"queue_state":"UNMERGEABLE"'; do
    fresh
    world "$(apr 315 "$more")"
    shep --once
    check "already asked for or in the queue ($more): no merge call" no_merge
    check "and the hold is left as it is ($more)" no_hold_delete
done
fresh
world "$(apr 315 '"labels":["hold","needs-agent"]')"
shep --once
check "labelled needs-agent: not enqueued" no_merge
check "named" has "315 NOT-ENQUEUED labelled needs-agent: an agent has it"
check "its hold is not touched" no_hold_delete

# The queue removed it after the approval: a person must approve the head again. An approval after the removal counts.
fresh
world "$(apr 316 '"event":["REMOVED","failed",100]')"
shep --once
check "an approval older than a queue removal is not enough" no_merge
check "named" has "316 NOT-ENQUEUED the approval is older than the merge queue's removal of it"
fresh
world "$(apr 316 '"event":["REMOVED","failed",5000],"comments":[["'"$(approved_body "$(sha_of 316)")"'",100,100]]')"
shep --once
check "a removal older than the approval is no obstacle" called "pr merge 316"

# The successful path removed hold. Neither a second pass nor the legacy drop refresh
# may silently put the PR back in the queue, including after the comment scrolls away.
fresh
world "$(apr 316)"
loop 1
world "$(apr 316 '"labels":[],"event":["REMOVED","failed",600]')"
loop 2
check "a drop after enqueue is reported once" test "$(event_count 'NOT-ENQUEUED 316 ')" == 1
check "no second merge call on a drop" test "$(merged_calls)" == 1
check "no indirect enqueue via the drop handler" uncalled "refresh "
world "$(apr 316 '"labels":[],"comments":[],"event":["REMOVED","failed",600]')"
shep --once
check "a deleted approval cannot switch on legacy retries" uncalled "refresh "

# A head is enqueued once, but every later drop of it is said: a session that queued it
# again by hand would otherwise wait for a merge that is not coming.
world "$(apr 316 '"labels":[],"event":["REMOVED","failed",500]')"
loop 2
check "a second drop of the same head is a second event" test "$(event_count 'NOT-ENQUEUED 316 ')" == 2
world "$(apr 316 '"event":["REMOVED","failed",400],"comments":[["'"$(approved_body "$(sha_of 316)")"'",100,100]]')"
loop 2
check "a fresh approval of a head enqueued before is answered, not ignored" test "$(event_count 'NOT-ENQUEUED 316 approved again')" == 1
check "and not enqueued a second time" test "$(merged_calls)" == 1
# An approval of an older head, queued by hand since: the drop is said as well.
fresh
world "$(apr 316 '"labels":[],"sha":"'"$(other_sha 6)"'"')"
loop 1
world "$(apr 316 '"labels":[],"sha":"'"$(other_sha 6)"'","event":["REMOVED","failed_checks",600]')"
loop 2
check "a drop is said although the same reason was said before it" test "$(event_count 'NOT-ENQUEUED 316 .*(left the queue: failed_checks)$')" == 1
check "with no indirect enqueue" uncalled "refresh "
# GitHub removes a merged entry a second before the pull request reads as merged.
fresh
world "$(apr 316)"
loop 1
world "$(apr 316 '"labels":[],"event":["REMOVED","merged",1]')"
loop 1
check "a merge in progress is no drop" test "$(event_count 'NOT-ENQUEUED 316 ')" == 0
# Auto-merge switched off without a queue entry leaves no removal behind.
world "$(apr 316 '"labels":[]')"
loop 1
check "just enqueued: GitHub gets time to show the entry" test "$(event_count 'NOT-ENQUEUED 316 ')" == 0
now_is $((NOW + 400))
loop 2
check "enqueued, and later neither queued nor auto-merge: said once" test "$(event_count 'NOT-ENQUEUED 316 was enqueued')" == 1
check "and never enqueued again" test "$(merged_calls)" == 1
now_is 1800000000

# A hold put on after the approval is somebody's stop, not the reviewer's leftover.
fresh
world "$(apr 322 '"labelled":[["hold",150000],["hold",50]]')"
loop 2
check "a hold newer than the approval stops it" no_merge
check "and is left on" no_hold_delete
check "said once" test "$(event_count 'NOT-ENQUEUED 322 hold was put on after the approval')" == 1
world "$(apr 322 '"labels":[],"labelled":[["hold",50]]')"
loop 1
check "taking that hold off lets it go" called "pr merge 322"
fresh
world "$(apr 322 '"labelled":[["hold",150000],["ci",50]]')"
shep --once
check "another label after the approval is no stop" called "pr merge 322"
fresh
world "$(apr 322 '"labelled":['"$(printf '["ci",50],%.0s' {1..19})"'["ci",50]]')"
shep --once
check "more label events than the poll reads: not assumed" no_merge

# The labels and checks of a poll are old after a long refresh: approved heads go first.
fresh
world '[{"n":323,"auto":true,"mergeable":"CONFLICTING","mss":"DIRTY","committed":900,"updated":900,"contexts":[]},'"$(apr 324 | sed 's/^.//')"
echo "REFRESHED 323 (merged main)" >"$FAKE_GH/refresh-323"
shep --once
check "an approved head is enqueued before a refresh starts" test "$(grep -nE '^(pr merge|refresh)' "$FAKE_GH/calls" | head -1 | cut -d: -f2 | cut -c1-12)" == "pr merge 324"
check "and the refresh still runs" called "refresh --rerun-flaky 323"

# Without a hold there is no quiet timer, so an endless wait is said here.
fresh
world "$(apr 325 '"labels":[],"contexts":'"$CI_GREEN")"
loop 2
check "an approved head that waits for hours is said once" test "$(event_count 'NOT-ENQUEUED 325 approved, but still waiting')" == 1
fresh
world "$(apr 325 '"labels":[],"contexts":'"$CI_GREEN"',"comments":[["'"$(approved_body "$(sha_of 325)")"'",600,600]]')"
loop 2
check "a wait of ten minutes is not" test -z "$(events)"

# Text others write reaches neither a shell nor a command line.
fresh
# shellcheck disable=SC2016  # the point: it must stay unexpanded
evil='$(touch '$T/owned')`touch '$T/owned'`;x'
world "$(apr 326 '"contexts":'"${APPROVAL_GREEN%]},[\"$evil\",\"COMPLETED\",\"FAILURE\"]]")"
loop 1
check "a check name is data" test ! -e "$T/owned"
# shellcheck disable=SC2016
check "and is printed as it is" test "$(event_count 'NOT-ENQUEUED 326 checks failed on the approved head: \$(touch')" == 1

# A merge call that fails: retried after 5 minutes, then reported once; the hold stays.
fresh
echo 'GraphQL: Pull request is not mergeable (enablePullRequestAutoMerge)' >"$FAKE_GH/merge-fail"
world "$(apr 317)"
loop 1
check "a failed merge is not ENQUEUED" lacks "317 ENQUEUED"
check "the failure is on the line" has "317 WAITING approved head 0000000 is green and mergeable; gh pr merge failed: GraphQL: Pull request is not mergeable"
check "the hold stays" no_hold_delete
check "nothing is recorded as enqueued" state_lacks '^enqueued:'
check "one try is no event" test -z "$(events)"
loop 1
check "a retry waits five minutes" test "$(merged_calls)" == 1
now_is $((NOW + 301))
loop 1
check "then tries again" test "$(merged_calls)" == 2
check "still no event" test -z "$(events)"
now_is $((NOW + 700))
loop 1
check "a third time" test "$(merged_calls)" == 3
now_is $((NOW + 1100))
loop 1
check "and no fourth" test "$(merged_calls)" == 3
check "one event says it failed three times" events_are "NOT-ENQUEUED 317 gh pr merge failed 3 times for 0000000: GraphQL: Pull request is not mergeable (enablePullRequestAutoMerge)"
rm -f "$FAKE_GH/merge-fail"
now_is $((NOW + 4 * 86400))
loop 1
check "ordinary state pruning cannot reopen a spent retry budget" test "$(merged_calls)" == 3
now_is 1800000000
# a rate limit stops the pass
fresh
: >"$FAKE_GH/merge-limit"
world "$(apr 318)"
shep --once
check "a rate limit on the merge ends the pass with exit 3" test "$CODE" == 3
check "and nothing is recorded as enqueued" state_lacks "^enqueued:"
# the hold label vanished already: still enqueued
fresh
echo 'gh: Label does not exist (HTTP 404)' >"$FAKE_GH/fail-message"
echo "repos/Majik-Gaming/majik/issues/319/labels/hold" >"$FAKE_GH/fail-path"
world "$(apr 319)"
shep --once
check "a hold that is already gone does not undo the enqueue" has "319 ENQUEUED"
fresh
echo 'gh: something broke (HTTP 500)' >"$FAKE_GH/fail-message"
echo "repos/Majik-Gaming/majik/issues/319/labels/hold" >"$FAKE_GH/fail-path"
world "$(apr 319)"
shep --once
check "a hold that cannot be removed is said" has "319 ENQUEUED approved head 0000000 is green and mergeable; enqueued; could not remove hold"
check "but it is still enqueued" called "pr merge 319"

# Only a named pull request or the whole list: the same.
fresh
world '[{"n":320,"labels":["hold"],"started":true,"committed":200000,"updated":600,"contexts":'"$APPROVAL_GREEN"',"comments":["'"$(approved_body "$(sha_of 320)")"'"]},{"n":321,"labels":["hold"],"started":true,"committed":200000,"updated":600,"contexts":'"$APPROVAL_GREEN"'}]'
shep --once 320
check "a named pull request is enqueued" called "pr merge 320"
fresh
world '[{"n":320,"labels":["hold"],"started":true,"committed":200000,"updated":600,"contexts":'"$APPROVAL_GREEN"',"comments":["'"$(approved_body "$(sha_of 320)")"'"]},{"n":321,"labels":["hold"],"started":true,"committed":200000,"updated":600,"contexts":'"$APPROVAL_GREEN"'}]'
shep --once
check "a held pull request without an approval is left alone" test "$(merged_calls)" == 1
check "and only the approved one is" called "pr merge 320"

# Never a hold removed otherwise, and never another way to merge.
check "no pass of this section merged any other way" uncalled "--admin"
check "or by squash without the queue flag" uncalled "--squash --match"

# ---- a refusal is a pause, not a stop (majik#6170, #6162) -----------------------------------------
# @@refusals-begin
# What gh api -i prints of a refused response, with the headers (GitHub's own clock is $NOW
# when the file is made), and the sidecars the stand-in turns into gh's stderr and exit.
NOW0=$NOW
utc() { date -u -d "@$1" +%Y-%m-%dT%H:%M:%SZ; }
refused_response() { # refused_response <file> <status> <body> [<header line>...]
    local file=$1 status=$2 body=$3
    shift 3
    {
        printf '[HTTP/2.0 %s Status\n' "$status"
        printf 'Date: %s\r\n' "$(date -u -d "@$NOW" '+%a, %d %b %Y %H:%M:%S GMT')"
        printf '%s\r\n' "$@"
        printf '\r\n%s]' "$body"
    } >"$file"
    printf '%s\n' "gh: refused (HTTP $status)" >"$file.err"
    echo 1 >"$file.exit"
}
PRIMARY='{"errors":[{"type":"RATE_LIMIT","code":"graphql_rate_limit","message":"API rate limit already exceeded for user ID 4242."}]}'
SECONDARY='{"message":"You have exceeded a secondary rate limit. Please wait a few minutes before you try again.","documentation_url":"x"}'
# quota_read <n> <seconds from GitHub's Date to the reset> — the hourly quota is used up
quota_read() {
    refused_response "$FAKE_GH/seq/$1" 200 "$PRIMARY" "x-ratelimit-limit: 5000" "x-ratelimit-used: 5000" \
        "x-ratelimit-remaining: 0" "x-ratelimit-reset: $((NOW + $2))" "x-ratelimit-resource: graphql" "x-github-request-id: ABCD:1234"
}
# plain_refusals <first> <last> — answers with no headers, as an older gh or a proxy gives them
plain_refusals() {
    local n
    for ((n = $1; n <= $2; n++)); do echo "ERROR gh: API rate limit exceeded for user ID 4242 (HTTP 403)" >"$FAKE_GH/seq/$n"; done
}
EMPTY_WORLD='[]'
LABEL_WORLD_FOR_LOOKUP='[{"n":43,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
RATE_LOG=$T/dir/logs/rate-limit.log
no_refusal_said() { ! grep -qi 'refused' "$T/stderr"; }
# the records of writes still owed, one a line
owed() { local f; for f in "$T/dir/owed"/[0-9]*-*; do [[ ! -e $f ]] || echo "${f##*/}"; done; }

# One refusal that says when the hour ends: one PAUSED, a wait of the reset minus GitHub's Date plus 5 s,
# one RESUMED once a read works, and the loop goes on.
fresh
world '[{"n":26,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
quota_read 1 600
loop 2
check "a refusal does not stop the loop (it is stopped by the test: exit 130)" test "$CODE" == 130
check "the wait is the reset minus the response's Date, plus 5 s, then the interval" test "$(waits)" == "605 90"
check "two reads: the refused one and the one after the wait" test "$(cat "$FAKE_GH/graphql-count")" == 2
check "PAUSED is said once, names the resource and that the hourly quota is used up, and when the next read is" \
    grep -qxF "$(utc "$NOW") PAUSED GitHub refused graphql (hourly quota used up); next read at $(utc $((NOW + 605)))" "$T/dir/events"
check "RESUMED follows the first read that works, before anything is written" \
    test "$(events | sed -E 's/\|WAKE.*//')" == "PAUSED GitHub refused graphql (hourly quota used up); next read at $(utc $((NOW + 605)))|RESUMED reads work again after 0 min"
check "one PAUSED and one RESUMED" test "$(event_count PAUSED) $(event_count RESUMED)" == "1 1"
check "the pull request is handled after the pause" test "$(count_calls 'issues/26/labels')" == 1
check "the open list is read with its headers" grep -qE -- ' -i ' "$FAKE_GH/queries"
check "and so is each write (label and comment)" test "$(grep -c '^POST repos/Majik-Gaming/majik/issues/26/' "$FAKE_GH/with-headers")" == 2
check "the refused response's headers are kept in one line of the log" test "$(wc -l <"$RATE_LOG")" == 1
check "with the counter, the reset, the resource and the request id" \
    grep -qxF "$(utc "$NOW") open-list http=200 limit=5000 used=5000 remaining=0 reset=$((NOW + 600)) resource=graphql retry-after=- request-id=ABCD:1234 type=RATE_LIMIT message=\"API rate limit already exceeded\"" "$RATE_LOG"
check "but not the account's id" test "$(grep -c 4242 "$RATE_LOG" "$T/dir/events" | grep -vc ':0$')" == 0
check "the state file records the pause" test "$(grep -cE '^watch:limit-(since|until|over) ' "$T/state")" == 3

# A secondary refusal: retry-after cannot shorten the poll interval (and it is a short refusal, not the hourly quota).
fresh
world "$EMPTY_WORLD"
refused_response "$FAKE_GH/seq/1" 403 "$SECONDARY" "retry-after: 42" "x-github-request-id: SEC:1"
loop 2
check "retry-after cannot shorten the poll interval" test "$(waits)" == "90 90"
check "it is said to be a short refusal" grep -qF "PAUSED GitHub refused graphql (short refusal); next read at $(utc $((NOW + 90)))" "$T/dir/events"
check "the 403 is logged with its retry-after" grep -qE 'http=403 .* retry-after=42 ' "$RATE_LOG"

# Inspect the server delay separately from the minimum time between polls.
server_delay() (
    # shellcheck disable=SC1091
    source "$here/pr-shepherd.sh"
    export PYTHON=$PY LOGS=$T/dir/logs
    mkdir -p "$LOGS"
    refused open-list graphql 1 - "$FAKE_GH/seq/1" && [[ $REFUSAL_WAIT == "$1" ]]
)
check "GitHub's stated delay is 42 s" server_delay 42
fresh
world "$EMPTY_WORLD"
refused_response "$FAKE_GH/seq/1" 429 "$SECONDARY" "retry-after: 142"
loop 2
check "a longer retry-after is honoured" test "$(waits)" == "142 90"

# No stated time (a refusal without headers): 60 s, doubling; still one PAUSED and one RESUMED.
fresh
world "$EMPTY_WORLD"
plain_refusals 1 3
loop 4
check "waits of 90 (floor), 120 and 240 s, then the interval" test "$(waits)" == "90 120 240 90"
check "four reads" test "$(cat "$FAKE_GH/graphql-count")" == 4
check "three refusals are one PAUSED and one RESUMED" test "$(event_count PAUSED) $(event_count RESUMED) $(event_count ERROR)" == "1 1 0"
check "the next read named in PAUSED is the first wait's" grep -qF "PAUSED GitHub refused graphql (short refusal); next read at $(utc $((NOW + 90)))" "$T/dir/events"

# Refusals that go on after the reset GitHub stated end the loop (3 after full stated waits).
fresh
world "$EMPTY_WORLD"
for n in 1 2 3 4 5; do quota_read "$n" 600; done
loop 9
check "four refusals, three full waits: the loop stops with exit 3" test "$CODE $(cat "$FAKE_GH/graphql-count") $(waits)" == "3 4 605 605 605"
check "it says so once, after the one PAUSED" events_are "PAUSED GitHub refused graphql (hourly quota used up); next read at $(utc $((NOW + 605)))|ERROR GitHub still refuses (graphql) after the waits; stopping the shepherd"
# 6 in a row with no stated time
fresh
world "$EMPTY_WORLD"
plain_refusals 1 7
loop 9
check "six refusals with no stated time stop the loop" test "$CODE $(cat "$FAKE_GH/graphql-count") $(waits)" == "3 6 90 120 240 480 900"
check "after one PAUSED and one ERROR" test "$(event_count PAUSED) $(event_count ERROR) $(event_count RESUMED)" == "1 1 0"
# a read that works in between starts the count again
fresh
world "$EMPTY_WORLD"
for n in 1 2 3; do quota_read "$n" 600; done
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/4"
for n in 5 6 7; do quota_read "$n" 600; done
loop 9
check "refusals counted again after a read that worked do not stop it early" test "$CODE $(event_count PAUSED) $(event_count RESUMED)" == "130 2 2"

# GitHub's clock, not the local one, and limits on the wait.
fresh
world "$EMPTY_WORLD"
quota_read 1 600
now_is $((NOW0 + 7200))
loop 1
check "a local clock two hours fast: the same wait" test "$(waits)" == "605"
now_is "$NOW0"
fresh
world "$EMPTY_WORLD"
quota_read 1 600
now_is $((NOW0 - 7200))
loop 1
check "and two hours slow" test "$(waits)" == "605"
now_is "$NOW0"
fresh
world "$EMPTY_WORLD"
quota_read 1 -100
loop 1
check "a past reset is clamped to 5 seconds" server_delay 5
check "a reset in the past still respects the poll interval" test "$(waits)" == "90"
fresh
world "$EMPTY_WORLD"
quota_read 1 86400
loop 1
check "a reset a day ahead waits an hour at most (3660 s)" test "$(waits)" == "3660"
fresh
world "$EMPTY_WORLD"
refused_response "$FAKE_GH/seq/1" 403 "$SECONDARY" "retry-after: $(printf '%05000d' 1 | tr 0 9)"
loop 1
check "so does a huge retry-after" test "$(waits)" == "3660"

# A stop signal in the pause ends the loop at once; a restart waits out the rest and says no second PAUSED.
fresh
world "$EMPTY_WORLD"
quota_read 1 600
loop 1
check "a stop during the pause ends the loop (exit 130) without another read" test "$CODE $(cat "$FAKE_GH/graphql-count")" == "130 1"
check "and PAUSED was said" test "$(event_count PAUSED) $(event_count RESUMED)" == "1 0"
rm -f "$FAKE_GH/sleeps"
loop 2
check "the restarted loop waits out the rest of the pause first, then the interval" test "$(waits)" == "605 90"
check "without a second PAUSED, and RESUMED once the read works" test "$(event_count PAUSED) $(event_count RESUMED)" == "1 1"

# A state file left by a loop that was killed in a pause.
fresh
world "$EMPTY_WORLD"
printf 'watch:limit-since %d\nwatch:limit-until %d\n' $((NOW - 7200)) $((NOW - 3600)) >"$T/state"
loop 1
check "a pause that ended long ago is no wait" test "$(waits)" == 90
check "the first read that works says RESUMED, from the old PAUSED" events_are "RESUMED reads work again after 120 min"
check "and the pause is closed in the state" test "$(grep -c '^watch:limit-over ' "$T/state")" == 1
fresh
world "$EMPTY_WORLD"
printf 'watch:limit-since %d\nwatch:limit-until %d\n' $((NOW - 10)) $((NOW + 86400)) >"$T/state"
loop 1
check "a stored wait of a day is cut to an hour" test "$(waits)" == 3660
check "and nothing is read before it is over" test ! -e "$FAKE_GH/graphql-count"
fresh
world "$EMPTY_WORLD"
printf 'watch:limit-since %d\nwatch:limit-until abc\n' $((NOW - 10)) >"$T/state"
loop 1
check "a damaged time is no wait" test "$(waits)" == 90
fresh
world "$EMPTY_WORLD"
printf 'watch:limit-since %d\nwatch:limit-until %d\nwatch:limit-over %d\n' $((NOW - 100)) $((NOW + 500)) $((NOW - 50)) >"$T/state"
loop 1
check "a pause that was closed is no pause: no wait, no RESUMED" test "$(waits) $(event_count RESUMED)" == "90 0"
fresh
world "$EMPTY_WORLD"
printf 'watch:limit-over 1\n' >"$T/state"
shep --once
check "the pause records are not pruned with the old ones" grep -q '^watch:limit-over 1$' "$T/state"

# --once does not wait.
fresh
world "$EMPTY_WORLD"
quota_read 1 600
shep --once
check "--once exits 3 on a refusal, without a wait" test "$CODE $(waits)" == "3 "
check "it says when the next read is allowed" grep -qF "the next read is allowed at $(utc $((NOW + 605)))" "$T/stderr"
check "and writes no event" test ! -e "$T/dir/events" -o ! -s "$T/dir/events"

# What counts as a refusal is read from the response (#6162), never searched for in pull request text.
fresh
# shellcheck disable=SC2016  # the text is meant to stay unexpanded
TEXTS='"title":"Docs: HTTP 403 API rate limit exceeded","comments":{"nodes":[{"body":"gh: API rate limit exceeded (HTTP 403)"}]},"body":"API rate limit exceeded; a secondary rate limit; abuse detection; $(touch '"$T"'/owned)"'
printf '%s' '{"data":{"repository":{"pullRequests":{"pageInfo":{"hasNextPage":false},"nodes":[{"number":9,'"$TEXTS"'}]}}},"errors":[{"type":"RESOURCE_LIMITS_EXCEEDED","message":"Resource limits for this query exceeded."},{"type":"NOT_FOUND","message":"Could not resolve to a PullRequest titled \"API rate limit exceeded\"."}]}' >"$FAKE_GH/graphql.json"
echo 'gh: Resource limits for this query exceeded. (rate limit notes)' >"$FAKE_GH/graphql.json.err"
echo 1 >"$FAKE_GH/graphql.json.exit"
loop 2
check "a failed poll whose pull request text says rate limit is not a refusal" test "$(event_count PAUSED) $(event_count ERROR)" == "0 0"
check "it is read again at the next poll, 90 s later" test "$(waits) $(cat "$FAKE_GH/graphql-count")" == "90 90 2"
check "nothing is written to the rate limit log" test ! -e "$RATE_LOG"
check "the text is data: nothing ran" test ! -e "$T/owned"
shep --once
check "--once says the read failed (exit 3), not that GitHub refused" grep -q 'could not read the pull requests' "$T/stderr"
fresh
printf '%s' '{"data":{"repository":{"pullRequests":{"pageInfo":{"hasNextPage":false},"nodes":[{"number":9,'"$TEXTS"'}]}}},"errors":[{"type":"RESOURCE_LIMITS_EXCEEDED","message":"Resource limits"}]}' >"$FAKE_GH/graphql.json"
echo 1 >"$FAKE_GH/graphql.json.exit"
shep --once
check "an error that is no refusal beside that text: the read failed, exit 3" test "$CODE" == 3
check "and nobody says GitHub refused" no_refusal_said
# the same for the lookup
fresh
world "$EMPTY_WORLD"
echo '{"data":{"repository":{"p42":null}},"errors":[{"type":"FORBIDDEN","message":"The title says: API rate limit exceeded, a secondary rate limit"}]}' >"$FAKE_GH/lookup.json"
echo 1 >"$FAKE_GH/lookup-exit"
loop 2 --wake-on-merge 42
check "a failed lookup with that text is no refusal" test "$(event_count PAUSED) $(lookups)" == "0 2"
check "the lookup is read with its headers" grep -qE -- ' -i ' "$FAKE_GH/lookup-queries"
# a refusal on the lookup is one too: the loop pauses and nothing is written by that pass
fresh
world "$LABEL_WORLD_FOR_LOOKUP"
echo "ERROR gh: GraphQL: You have exceeded a secondary rate limit" >"$FAKE_GH/lookup-seq/1"
looked 42 MERGED
loop 1 --wake-on-merge 42
check "a refusal on the lookup pauses the loop" test "$(event_count PAUSED) $(lookups)" == "1 1"
check "and nothing was labelled by that pass" uncalled "issues/43/"
# words of a refusal on the stderr of a call that worked are nothing
fresh
world "$EMPTY_WORLD"
echo 'gh: API rate limit exceeded for user ID 4242 (HTTP 403)' >"$FAKE_GH/graphql.json.err"
loop 1
check "stderr words do not count when the call succeeded" test "$(event_count PAUSED) $(waits)" == "0 90"
# a refusal beside partial data is one, with exit status 1 or 0
fresh
printf '%s' '{"data":{"repository":{"pullRequests":{"pageInfo":{"hasNextPage":false},"nodes":[]}}},"errors":[{"type":"RATE_LIMIT","message":"x"}]}' >"$FAKE_GH/graphql.json"
loop 1
check "a RATE_LIMIT error beside data is a refusal (status 0)" test "$(event_count PAUSED)" == 1
fresh
printf '%s' '{"data":{"repository":{"pullRequests":{"pageInfo":{"hasNextPage":false},"nodes":[]}}},"errors":[{"code":"graphql_rate_limit","message":"x"}]}' >"$FAKE_GH/graphql.json"
echo 1 >"$FAKE_GH/graphql.json.exit"
loop 1
check "so is an error with the code graphql_rate_limit (status 1)" test "$(event_count PAUSED)" == 1
# 403 and 429 are refusals only with retry-after or an exhausted counter
fresh
refused_response "$FAKE_GH/seq/1" 403 '{"message":"Resource not accessible by integration"}' "x-ratelimit-remaining: 4000"
world "$EMPTY_WORLD"
loop 2
check "a 403 with quota left and no retry-after is not a refusal" test "$(event_count PAUSED) $(paste -sd' ' "$FAKE_GH/sleeps")" == "0 90 90"
fresh
refused_response "$FAKE_GH/seq/1" 429 '{"message":"Slow down"}' "x-ratelimit-remaining: 0" "x-ratelimit-reset: $((NOW + 30))"
world "$EMPTY_WORLD"
loop 2
check "a 429 with an exhausted counter is" test "$(event_count PAUSED) $(waits)" == "1 90 90"
# a log of a refresh: only gh's own lines count, a commit subject does not
fresh
world "$CONFLICTED"
printf '%s\n' '3f2a1b6 gh: API rate limit exceeded (HTTP 403)' '  gh: API rate limit exceeded (quoted, indented)' >"$FAKE_GH/refresh-error"
loop 1
check "a refresh log with the words in a commit subject is not a refusal" test "$(event_count PAUSED) $(count_calls 'refresh --rerun-flaky 40')" == "0 1"
fresh
world "$CONFLICTED"
printf '%s\n' 'gh: You have exceeded a secondary rate limit (HTTP 403)' >"$FAKE_GH/refresh-error"
loop 1
check "but a line of gh's own is" test "$(event_count PAUSED)" == 1

# Two pages with headers are one list; --dry-run says what a pass costs.
fresh
world '[{"n":24,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RUNNING"'}]'
sed 's/^{"data": {/{"data": {"rateLimit": {"cost": 2}, /' "$FAKE_GH/graphql.json" >"$T/page1.json"
world '[{"n":25,"auto":true,"committed":900,"updated":900,"contexts":'"$CI_RUNNING"'}]'
sed 's/^{"data": {/{"data": {"rateLimit": {"cost": 2}, /' "$FAKE_GH/graphql.json" >"$T/page2.json"
{
    printf '[HTTP/2.0 200 OK\nDate: Fri, 15 Jan 2027 08:00:00 GMT\r\nx-ratelimit-remaining: 4900\r\n\r\n'
    cat "$T/page1.json"
    printf ',HTTP/2.0 200 OK\nDate: Fri, 15 Jan 2027 08:00:00 GMT\r\nx-ratelimit-remaining: 4898\r\n\r\n'
    cat "$T/page2.json"
    printf ']'
} >"$FAKE_GH/seq/1"
shep --once --dry-run
check "the pull requests of both pages are read (headers and all)" test "$(grep -c -E '^2[45] WAITING' <<<"$OUT")" == 2
check "--dry-run prints what the read costs" grep -qF 'points: open list 4 (2 pages), lookup 0; 4 a pass, about 160 an hour at 90 s' "$T/stderr"
check "and the query asks for it, 25 to a page" grep -qF 'rateLimit { cost }' "$FAKE_GH/queries"
check "(25 pull requests to a page)" grep -qF 'first: 25' "$FAKE_GH/queries"

# Under 1,000 points left (#7000): one warning for each quota window.
low_quota() { # low_quota <file> <remaining> <reset>
    {
        printf 'HTTP/2.0 200 OK\r\nx-ratelimit-remaining: %s\r\nx-ratelimit-reset: %s\r\n\r\n' "$2" "$3"
        cat "$FAKE_GH/graphql.json"
    } >"$1"
}
fresh
world "$EMPTY_WORLD"
low_quota "$FAKE_GH/seq/1" 999 "$((NOW + 600))"
low_quota "$FAKE_GH/seq/2" 500 "$((NOW + 600))"
low_quota "$FAKE_GH/seq/3" 4000 "$((NOW + 4200))"
loop 3
check "a low quota is said once in its window, with what is left and the reset" test "$(event_count QUOTA) $(grep -c -E 'QUOTA 999 GraphQL points left until [0-9:]{5}Z' <<<"$OUT")" == "1 1"
fresh
world "$EMPTY_WORLD"
low_quota "$FAKE_GH/seq/1" 1000 "$((NOW + 600))"
loop 1
check "1,000 left is not low" test "$(event_count QUOTA)" == 0

# A refusal in the middle of a two-write action: nothing is repeated, and what is owed is written after the pause.
fresh
world "$(apr 301)"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
echo "repos/Majik-Gaming/majik/issues/301/labels/hold" >"$FAKE_GH/limit-path"
echo 1 >"$FAKE_GH/limit-times"
printf 'HTTP/2.0 403 Forbidden\nDate: %s\r\nretry-after: 30\r\n\r\n{"message":"You have exceeded a secondary rate limit."}' "$(date -u -d "@$NOW" '+%a, %d %b %Y %H:%M:%S GMT')" >"$FAKE_GH/limit-response"
loop 2
check "the merge was made once" test "$(merged_calls)" == 1
check "the hold was asked off twice: refused, then written after the pause" test "$(count_calls 'DELETE repos/Majik-Gaming/majik/issues/301/labels/hold')" == 2
check "the pause respects the poll interval after a write" test "$(waits)" == "90 90"
check "ENQUEUED says the hold waits for the pause" grep -qF 'ENQUEUED 301 approved head 0000000 is green: enqueued, hold removal refused (rate limited): will recheck after the pause' "$T/dir/events"
check "then PAUSED and RESUMED" test "$(event_count PAUSED) $(event_count RESUMED)" == "1 1"
check "nothing is owed any more" test -z "$(owed)"
check "no second merge call, and nothing but the merge and the hold" test "$(grep -vc '^pr merge\|^DELETE' "$FAKE_GH/calls")" == 0
# the same, but the hold was put on again meanwhile, the head moved, it merged, or the hold went
for variant in 'changed|"labelled":[["hold",-5]]' 'head|"sha":"'"$(other_sha 301)"'"' 'gone|"labels":[]'; do
    reason=${variant%%|*}
    fresh
    world "$(apr 301)"
    cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
    world "$(apr 301 "${variant#*|}")"
    cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
    echo "repos/Majik-Gaming/majik/issues/301/labels/hold" >"$FAKE_GH/limit-path"
    echo 1 >"$FAKE_GH/limit-times"
    loop 2
    check "owed hold dropped unwritten when it is $reason: one DELETE, one merge" test "$(count_calls 'DELETE repos/Majik-Gaming/majik/issues/301/labels/hold') $(merged_calls)" == "1 1"
    check "and it says so ($reason)" grep -qF "dropped the owed hold of #301 unwritten ($reason)" "$T/stderr"
    check "nothing is owed after ($reason)" test -z "$(owed)"
done
fresh
world "$(apr 301)"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
looked 301 MERGED
echo "repos/Majik-Gaming/majik/issues/301/labels/hold" >"$FAKE_GH/limit-path"
echo 1 >"$FAKE_GH/limit-times"
loop 2
check "owed hold dropped when the pull request merged meanwhile" test "$(count_calls 'DELETE repos/Majik-Gaming/majik/issues/301/labels/hold')" == 1
check "a merge during the first pause still reaches the follower" test "$(event_count 'MERGED 301')" == 1
check "(closed)" grep -qF "dropped the owed hold of #301 unwritten (closed)" "$T/stderr"
# nothing refused: the hold is removed once, nothing stays owed, and a later pass does not remove it again
fresh
world "$(apr 301)"
shep --once
check "an enqueue whose hold removal works leaves nothing owed" test "$(count_calls 'DELETE repos/Majik-Gaming/majik/issues/301/labels/hold') $(owed | wc -l)" == "1 0"
shep --once
check "and a later pass neither merges nor removes the hold again" test "$(count_calls 'DELETE repos/Majik-Gaming/majik/issues/301/labels/hold') $(merged_calls)" == "1 1"
# --once: left owed, written by the next pass
fresh
world "$(apr 301)"
echo "repos/Majik-Gaming/majik/issues/301/labels/hold" >"$FAKE_GH/limit-path"
echo 1 >"$FAKE_GH/limit-times"
shep --once
check "--once refused on the hold: exit 3, the hold owed" test "$CODE $(owed)" == "3 301-hold"
shep --once
check "the next pass writes it, with no second merge" test "$(count_calls 'DELETE repos/Majik-Gaming/majik/issues/301/labels/hold') $(merged_calls) $(owed | wc -l)" == "2 1 0"

# Label written, comment refused: the comment is written once after the pause.
LABEL_WORLD='[{"n":43,"auto":true,"committed":900,"updated":900,"contexts":[]}]'
fresh
world "$LABEL_WORLD"
echo "repos/Majik-Gaming/majik/issues/43/comments" >"$FAKE_GH/limit-path"
echo 1 >"$FAKE_GH/limit-times"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[{"n":43,"auto":true,"labels":["needs-agent"],"labelled":[["hold",150000],["needs-agent",0]],"committed":900,"updated":900,"contexts":[]}]'
loop 2
check "the label was written once" test "$(count_calls 'issues/43/labels')" == 1
check "the comment was tried twice: refused, then written" test "$(count_calls 'POST repos/Majik-Gaming/majik/issues/43/comments')" == 2
check "PAUSED and RESUMED once each, the WAKE once" test "$(event_count PAUSED) $(event_count RESUMED) $(event_count WAKE)" == "1 1 1"
check "the comment is no longer owed" test -z "$(owed)"
# the comment is there already (written by the first try, which GitHub refused only on the way back)
fresh
world "$LABEL_WORLD"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[{"n":43,"auto":true,"committed":900,"updated":900,"contexts":[],"comments":["<!-- pr-shepherd:noci:'"$(sha_of 43)"' -->\\nneeds-agent"]}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
echo "repos/Majik-Gaming/majik/issues/43/comments" >"$FAKE_GH/limit-path"
echo 1 >"$FAKE_GH/limit-times"
loop 2
check "an owed comment that is already there is dropped unwritten" test "$(count_calls 'POST repos/Majik-Gaming/majik/issues/43/comments')" == 1
check "(done)" grep -qF "dropped the owed comment of #43 unwritten (done)" "$T/stderr"
# Leave a real record behind and restart with only its comment text changed.
fresh
world "$LABEL_WORLD"
echo "repos/Majik-Gaming/majik/issues/43/comments" >"$FAKE_GH/limit-path"
echo 1 >"$FAKE_GH/limit-times"
shep --once
: >"$FAKE_GH/calls"
world '[{"n":43,"auto":true,"labels":["needs-agent"],"labelled":[["hold",150000],["needs-agent",0]],"committed":900,"updated":900,"contexts":[]}]'
# shellcheck disable=SC2016  # the text is meant to stay unexpanded
sed -i '4cCI never started for $(touch '"$T"'/owned2) `touch '"$T"'/owned2`' "$T/dir/owed/43-comment"
loop 2
check "a comment owed across restart is written once" test "$(count_calls 'POST repos/Majik-Gaming/majik/issues/43/comments')" == 1
check "the text it had was not run" test ! -e "$T/owned2"
# shellcheck disable=SC2016
check "and was written as it was" called 'CI never started for $(touch'
check "and the auto-merge note" called 'Auto-merge is still on'
check "nothing is owed after" test -z "$(owed)"
# a damaged or foreign record is dropped, not run
fresh
mkdir -p "$T/dir/owed"
world "$EMPTY_WORLD"
printf 'garbage\n' >"$T/dir/owed/43-comment"
printf '%s\n' noci "$(sha_of 44)" "$NOW" why 0 >"$T/dir/owed/44-comment"
printf 'x\n' >"$T/dir/owed/not-a-record"
shep --once
check "a damaged owed record is dropped without a call" uncalled POST
check "the pull request that is no longer open too" test -z "$(owed)"
# Review regressions. No write based on an old snapshot, even across a stop/restart.
hold_refused() {
    fresh
    world "$(apr 301)"
    echo "repos/Majik-Gaming/majik/issues/301/labels/hold" >"$FAKE_GH/limit-path"
    echo 1 >"$FAKE_GH/limit-times"
    shep --once
}
for change in '"comments":[]' '"started":false' '"review_id":"replacement"' '"label_id":"replacement"' '"force":60' '"draft":true' '"labels":["hold","needs-agent"]' \
              '"labels":["hold","other"]' '"more_labels":true' '"labelled":[["hold",0]]' \
              '"comments":["'"$(approved_body "$(sha_of 301)")"'","<!-- review:start -->"]'; do
    hold_refused
    world "$(apr 301 "$change")"
    shep --once
    check "no stale hold removal after $change" test "$(count_calls DELETE) $(merged_calls) $(owed | wc -l)" == "1 1 0"
done
hold_refused
shep --once 302
check "a targeted pass leaves unrelated work alone" test "$(count_calls DELETE) $(owed)" == "1 301-hold"
: >"$T/state"
world "$(apr 301 '"queue":true')"
shep --once
check "no hold removal without the successful enqueue record" test "$(count_calls DELETE) $(owed | wc -l)" == "1 0"
hold_refused
now_is $((NOW0 + 86400))
loop 1
check "an abandoned write expires even at the same head" test "$(count_calls DELETE) $(owed | wc -l)" == "1 0"
now_is "$NOW0"
hold_refused
echo "ERROR gh: API rate limit exceeded" >"$FAKE_GH/lookup-seq/1"
loop 1 --wake-on-merge 42
check "a refused lookup prevents replay on a partial pass" test "$(count_calls DELETE) $(owed)" == "1 301-hold"
world '[]'
looked 301 CLOSED
loop 2
check "a closed PR cancels the write on restart" test "$(count_calls DELETE) $(owed | wc -l)" == "1 0"
fresh
world "$LABEL_WORLD"
echo "repos/Majik-Gaming/majik/issues/43/comments" >"$FAKE_GH/limit-path"
echo 1 >"$FAKE_GH/limit-times"
loop 2
check "a removed needs-agent label cancels its comment" test "$(count_calls issues/43/comments) $(owed | wc -l)" == "1 0"

fresh
world "$(apr 301)"
echo "repos/Majik-Gaming/majik/issues/301/labels/hold" >"$FAKE_GH/limit-path"
echo 1 >"$FAKE_GH/limit-times"
start_loop "$T/paused" --loop
first=$LOOP_PID
until_ok "the loop pauses with a removal outstanding" grep -q ' PAUSED ' "$T/dir/events"
shep --loop
check "the paused owner still excludes a second loop" test "$CODE" == 4
shep --stop
reap "$first"
check "stop during the wait does not replay the write" test "$CODE $(count_calls DELETE)" == "130 1"
shep --once
check "--once cannot bypass a stopped loop's pause" test "$CODE $(cat "$FAKE_GH/graphql-count") $(count_calls DELETE)" == "3 1 1"
world "$(apr 301 '"comments":[]')"
loop 2
check "restart after withdrawal neither merges nor deletes again" test "$(count_calls DELETE) $(merged_calls) $(owed | wc -l)" == "1 1 0"
check "the only enqueue pins the approved commit" called "--match-head-commit $(sha_of 301)"

fresh
world "$EMPTY_WORLD"
echo 'ERROR gh: Could not resolve "API rate limit exceeded" (HTTP 404)' >"$FAKE_GH/seq/1"
echo 'ERROR gh: Bad credentials (HTTP 401)' >"$FAKE_GH/seq/2"
echo 'ERROR dial tcp: network down' >"$FAKE_GH/seq/3"
echo 'ERROR gh: HTTP 503 Service Unavailable' >"$FAKE_GH/seq/4"
loop 5
check "ordinary failures surface and recover without a pause" test "$(event_count PAUSED) $(event_count ERROR) $(event_count OK)" == "0 1 1"

fresh
world "$EMPTY_WORLD"
mkdir -p "$T/dir/logs"
head -c 1048576 /dev/zero >"$RATE_LOG"
refused_response "$FAKE_GH/seq/1" 200 '{"errors":[{"type":"RATE_LIMIT","message":"API rate limit exceeded for 4242. ghp_PRIVATE user@example.invalid"}]}' \
    "retry-after: 0" "x-ratelimit-resource: private" "x-github-request-id: ghp_PRIVATE"
loop 2
check "the refusal log rotates at 1 MiB" test -f "$RATE_LOG.1"
check "the new log has one short line" test "$(wc -c <"$RATE_LOG")" -lt 512
check "no free-form details from messages or headers" test "$(grep -acE '4242|PRIVATE|@|private' "$RATE_LOG")" == 0
check "zero is clamped to 5 seconds" server_delay 5
check "retry-after zero cannot cause a rapid poll" test "$(waits)" == "90 90"

fresh
world "$(apr 301)"
: >"$FAKE_GH/merge-limit"
loop 8
check "successful reads cannot hide a persistently refused write" test "$CODE $(merged_calls) $(count_calls DELETE)" == "3 6 0"
check "no label removal on failed enqueue" uncalled DELETE

# On REST writes gh does not slurp. No rate-limit words on stderr needed.
for status in 403 429; do
    for reason in quota secondary; do
        fresh
        world "$LABEL_WORLD"
        echo 'repos/Majik-Gaming/majik/issues/43/labels' >"$FAKE_GH/limit-path"
        echo 1 >"$FAKE_GH/limit-times"
        if [[ $reason == quota ]]; then
            header='x-ratelimit-remaining: 0'
            message='API rate limit exceeded for user ID 4242.'
        else
            header='Retry-After: 121'
            message='You have exceeded a secondary rate limit.'
        fi
        printf 'HTTP/2.0 %s Status\n%s\r\n\r\n{"message":"%s"}' "$status" "$header" "$message" >"$FAKE_GH/limit-response"
        loop 1
        check "REST $status $reason pauses before the comment" test "$(event_count PAUSED) $(count_calls issues/43/comments)" == "1 0"
        check "REST $status $reason logs the status" grep -qF "label http=$status " "$RATE_LOG"
    done
done

hold_refused
echo 'repos/Majik-Gaming/majik/issues/301/labels/hold' >"$FAKE_GH/fail-path"
echo 'gh: Bad credentials (HTTP 401)' >"$FAKE_GH/fail-message"
loop 2
check "a failed replay is visible to the follower and not repeated" test "$(event_count ERROR) $(count_calls DELETE) $(owed | wc -l)" == "1 2 0"
hold_refused
echo 1 >"$FAKE_GH/limit-times"
loop 2
check "a second refusal keeps the same obligation until success" test "$(count_calls DELETE) $(merged_calls) $(owed | wc -l)" == "3 1 0"
hold_refused
echo 'repos/Majik-Gaming/majik/issues/301/labels/hold' >"$FAKE_GH/fail-path"
echo 'gh: Label does not exist (HTTP 404)' >"$FAKE_GH/fail-message"
loop 2
check "an already removed label ends the replay" test "$(event_count ERROR) $(count_calls DELETE) $(owed | wc -l)" == "0 2 0"

fresh
world "$(apr 301)"
sed 's/"hasNextPage": false/"hasNextPage": true/' "$FAKE_GH/graphql.json" >"$FAKE_GH/seq/1"
shep --once
check "an incomplete open list cannot authorize an enqueue" test "$CODE $(merged_calls)" == "3 0"
fresh
world "$EMPTY_WORLD"
looked 42 CLOSED
sed -i 's/"data": {/"data": {"rateLimit": {"cost": 1}, /' "$FAKE_GH/graphql.json"
sed -i 's/"data":{/"data":{"rateLimit":{"cost":1},/' "$FAKE_GH/lookup.json"
shep --once --dry-run --wake-on-merge 42
check "the lookup contributes its points" grep -qF 'points: open list 1 (1 pages), lookup 1; 2 a pass' "$T/stderr"
looked 42 CLOSED
shep --once --dry-run --wake-on-merge 42
check "a missing lookup cost leaves the total unknown" grep -qF 'did not report the cost' "$T/stderr"
fresh
world "$LABEL_WORLD"
touch "$FAKE_GH/create-limit"
loop 1
check "a refusal creating the label pauses before any PR writes" test "$(event_count PAUSED) $(count_calls issues/43/)" == "1 0"

fresh
world "$EMPTY_WORLD"
refused_response "$FAKE_GH/seq/1" 200 '{"data":null,"errors":[{"type":"RATE_LIMIT","message":"API rate limit exceeded for user ID 4242."}]}' \
    'X-RateLimit-Remaining: 0' "X-RateLimit-Reset: $((NOW + 400))"
echo 'gh: API rate limit exceeded for user ID 4242.' >"$FAKE_GH/seq/1.err"
loop 2
check "HTTP 200 with null data and gh diagnostic waits for reset" test "$(waits)" == "405 90"
fresh
world "$EMPTY_WORLD"
refused_response "$FAKE_GH/seq/1" 200 '{"errors":[{"message":"You have exceeded a secondary rate limit."}]}' 'Retry-After: 123'
loop 2
check "GraphQL secondary limits can also be HTTP 200" test "$(waits)" == "123 90"

fresh
world "$(apr 301)"
: >"$FAKE_GH/merge-limit"
echo "rm -f '$FAKE_GH/merge-limit'" >"$FAKE_GH/on-sleep/1"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world "$(apr 301 '"sha":"'"$(other_sha 301)"'"')"
loop 2
check "a refused enqueue never follows a push to an unapproved head" test "$(merged_calls) $(count_calls DELETE) $(event_count NOT-ENQUEUED)" == "1 0 1"

fresh
world "$LABEL_WORLD"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[{"n":43,"auto":true,"labels":["needs-agent"],"labelled":[["hold",150000],["needs-agent",20],["needs-agent",1]]}]'
echo "repos/Majik-Gaming/majik/issues/43/comments" >"$FAKE_GH/limit-path"
echo 1 >"$FAKE_GH/limit-times"
loop 2
check "removing and replacing needs-agent cancels a pending comment" test "$(count_calls issues/43/comments) $(owed | wc -l)" == "1 0"
# @@refusals-end

# Every row of the routes matches a file of the engine, so a moved folder is seen.
routes_match() ( # routes_match <routes file>
    git -C "$repo" ls-files >"$T/tracked"
    "$PY" -I - "$1" "$T/tracked" <<'PY'
import re, sys
files = open(sys.argv[2], encoding='utf-8').read().splitlines()
status = 0
rows = 0
for line in open(sys.argv[1], encoding='utf-8'):
    line = line.rstrip('\r\n')
    if not line or line.startswith('#'):
        continue
    rows += 1
    parts = line.split('\t')
    if len(parts) != 2 or not parts[1].strip():
        print('not "regex<TAB>reason":', line, file=sys.stderr)
        status = 1
    elif not any(re.search(parts[0], f) for f in files):
        print('matches no tracked file:', parts[0], file=sys.stderr)
        status = 1
sys.exit(status or (0 if rows else 1))
PY
)
check "every route matches a tracked file" routes_match "$here/review-routes.txt"
printf '^Majik\\.Core/NoSuchFolder/\tgone\n' >"$T/stale-routes"
stale_route_fails() { ! routes_match "$T/stale-routes"; }
check "a route that matches nothing fails" stale_route_fails

if command -v shellcheck >/dev/null; then
    # A failure prints what shellcheck found, so a red CI run says what is wrong.
    if findings=$(shellcheck "$here/pr-shepherd.sh" "$here/pr-shepherd.tests.sh" 2>&1); then
        echo "ok   shellcheck is clean"
    else
        echo "FAIL shellcheck is clean"
        echo "$findings"
        failures=$((failures + 1))
    fi
fi


# ---- the watcher refreshes a conflicted draft by itself (#6178) -------------------------------------

# drx <number> <contexts> [more fields] — a draft that conflicts with main
drx() { echo '[{"n":'"$1"',"draft":true,"contexts":'"$2"',"mergeable":"CONFLICTING","mss":"DIRTY"'"${3:+,$3}"'}]'; }
dr() { drx "$1" "$CI_GREEN" "${2:-}"; }
sha_of() { printf '%040d' "$1"; }
# at_s <seconds> <spec> [args] — one pass that many seconds into the case
at_s() {
    local seconds=$1 spec=$2
    shift 2
    now_is $((1800000000 + seconds))
    world "$spec"
    shep --once "$@"
}
# preload <number> [seconds] — its head has already stood that long (default 400 s)
preload() { printf 'hseen:%s:%s %s\n' "$1" "$(sha_of "$1")" "$((NOW - ${2:-400}))" >>"$T/state"; }
prepares() { local n; n=$(count_calls ' --prepare '); echo "${n:-0}"; }
publishes() { local n; n=$(count_calls ' --publish '); echo "${n:-0}"; }
discards() { local n; n=$(count_calls ' --discard '); echo "${n:-0}"; }
# Nothing but the refresh script was called: no label, comment, ready, enqueue or merge.
fresh0() { fresh; now_is 1800000000; }
only_git_work() { ! grep -qvE '^refresh --jobs-dir ' "$FAKE_GH/calls" 2>/dev/null; }
now_is 1800000000

# A draft already contains the frozen baseRefOid. Only the repository's main has moved.
fresh0
preload 309
old_main=$(printf 'b%.0s' {1..40})
new_main=$(printf 'a%.0s' {1..40})
echo "$old_main" >"$FAKE_GH/prepare-current-309"
world "$(dr 309)" "$new_main"
loop 2
check "the pending refresh names the repository's main" test "$(event_count 'REFRESH 309 draft conflicts with main, pending 0000000 on aaaaaaa')" == 1
check "the stale base does not make the draft appear up to date" test "$(event_count 'REFRESH 309 draft refresh discarded: the branch already holds main')" == 0
check "the draft is prepared on current main and published" test "$(publishes) $(event_count 'REFRESH 309 draft refreshed')" == "1 1"
check "the refresh uses one GraphQL read per pass" test "$(cat "$FAKE_GH/graphql-count")" == 2

fresh0
preload 309
world "$(dr 309)" "$old_main"
sed 's/"hasNextPage": false/"hasNextPage": true/' "$FAKE_GH/graphql.json" >"$T/first-page"
world '[]' "$new_main"
printf '[%s,%s]\n' "$(cat "$T/first-page")" "$(cat "$FAKE_GH/graphql.json")" >"$FAKE_GH/graphql.json"
shep --once
check "the latest page supplies main for drafts on earlier pages" called " --prepare d309-0000000-aaaaaaa-1800000000 309 branch-309 $(sha_of 309) $new_main"

fresh0
preload 309
for _ in {1..3}; do printf 'dtry:309:%s:%s %s\n' "$(sha_of 309)" "$old_main" "$NOW"; done >>"$T/state"
printf 'draft-wake:309:%s %s\n' "$(sha_of 309)" "$NOW" >>"$T/state"
echo "$old_main" >"$FAKE_GH/prepare-current-309"
world "$(dr 309)" "$new_main"
loop 2
check "an old exhausted retry record and wake do not block a refresh" test "$(prepares) $(publishes) $(event_count 'WAKE 309 ')" == "1 1 0"
check "the new base gets its own attempt budget" test "$(grep -cF "dtry:309:$(sha_of 309):$new_main " "$T/state")" == 1

# -- the 180 seconds the head must stand
for variant in '[]' "$CI_GREEN" "$CI_RUNNING" "$CI_RED" "$CI_GREEN|stale" "$CI_GREEN|unknown"; do
    extra=''
    contexts=${variant%%|*}
    [[ $variant != *'|stale' ]] || extra='"check_sha":"previous"'
    [[ $variant != *'|unknown' ]] || extra='"mergeable":"UNKNOWN"'
    fresh0
    at_s 0 "$(drx 118 "$contexts" "$extra")"
    at_s 90 "$(drx 118 "$contexts" "$extra")"
    at_s 179 "$(drx 118 "$contexts" "$extra")"
    check "no build at 179 seconds (${variant:0:30})" test "$(prepares)" == 0
    check "the conflict is said as pending, not as a wake" has "118 DRAFT-CONFLICT (conflicts with main; the watcher refreshes it once its head has stood 180 s)"
    at_s 180 "$(drx 118 "$contexts" "$extra")"
    check "one prepare at 180 seconds, whatever the checks (${variant:0:30})" test "$(prepares)" == 1
    check "with the head, the branch and the main commit it read" called " --prepare d118-0000000-bbbbbbb-1800000180 118 branch-118 $(sha_of 118) $(printf 'b%.0s' {1..40})"
    at_s 270 "$(drx 118 "$contexts" "$extra")"
    check "published on the next pass, with the main it read then" called " --publish d118-0000000-bbbbbbb-1800000180 118 branch-118 $(sha_of 118) $(printf 'b%.0s' {1..40})"
    check "and said" has "REFRESH 118 draft refreshed 0000000 -> ccccccc, waiting for CI"
    check "nothing but the refresh script was called" only_git_work
    at_s 600 "$(drx 118 "$contexts" "$extra")"
    check "a head that was refreshed is not prepared again" test "$(prepares) $(publishes)" == "1 1"
done
# main moves on while the same head stands: UNKNOWN alone waits
fresh0
at_s 0 "$(drx 118 "$CI_GREEN" '"mergeable":"UNKNOWN","mss":"UNKNOWN"')"
at_s 500 "$(drx 118 "$CI_GREEN" '"mergeable":"UNKNOWN","mss":"UNKNOWN"')"
check "unknown mergeability alone starts nothing" test "$(prepares)" == 0
# a head change resets the wait, also A -> B -> A
fresh0
at_s 0 "$(drx 118 "$CI_GREEN" '"sha":"'"$(sha_of 1)"'"')"
at_s 179 "$(drx 118 "$CI_GREEN" '"sha":"'"$(sha_of 2)"'"')"
at_s 358 "$(drx 118 "$CI_GREEN" '"sha":"'"$(sha_of 2)"'"')"
check "a new head at 179 seconds starts the wait again: nothing 179 seconds later" test "$(prepares)" == 0
at_s 359 "$(drx 118 "$CI_GREEN" '"sha":"'"$(sha_of 1)"'"')"
at_s 538 "$(drx 118 "$CI_GREEN" '"sha":"'"$(sha_of 1)"'"')"
check "the first head again after another: its wait starts again (179 seconds)" test "$(prepares)" == 0
at_s 539 "$(drx 118 "$CI_GREEN" '"sha":"'"$(sha_of 1)"'"')"
check "and 180 seconds later it is prepared" test "$(prepares)" == 1
# the wait does not start with the conflict: a clean head that conflicts later has stood long enough
fresh0
at_s 0 "$(drx 118 "$CI_GREEN" '"mergeable":"MERGEABLE","mss":"CLEAN"')"
at_s 1000 "$(dr 118)"
check "a head seen clean for 1000 seconds that now conflicts is prepared at once" test "$(prepares)" == 1
# a dry run starts nothing and records nothing
fresh0
preload 118
world "$(dr 118)"
shep --once --dry-run
check "a dry run starts no preparation" test "$(prepares)" == 0
check "and writes nothing to the state" test "$(grep -c . "$T/state")" == 1
# a pass that names other pull requests leaves this one alone
fresh0
preload 118
world "$(dr 118)"
shep --once 999
check "a named pass of another pull request does not prepare it" test "$(prepares)" == 0
shep --once 118
check "a pass that names it does" test "$(prepares)" == 1
# --wake-on-merge alone limits nothing: the watcher runs with numbers to be told about
fresh0
preload 118
world "$(dr 118)"
looked 999 OPEN
shep --once --wake-on-merge 999
check "a --wake-on-merge number does not keep another draft from being refreshed" test "$(prepares)" == 1

# -- what the preparation says, and what is told
fresh0
preload 302
world "$(dr 302 '"body":"Built by: Claude"')"
loop 3
check "a draft with a conflict in generated tables is refreshed: pending, then published" events_are \
    "REFRESH 302 draft conflicts with main, pending 0000000 on bbbbbbb|REFRESH 302 draft refreshed 0000000 -> ccccccc, waiting for CI (the first refresh through the publish guard: watch it, record the outcome on Majik-Gaming/majik#6178)"
check "one prepare, one publish, and the job is dropped" test "$(prepares) $(publishes) $(discards)" == "1 1 1"
check "nothing was labelled, commented on, marked ready, enqueued or merged" only_git_work
check "no job is left" test -z "$(ls "$T/dir/jobs" 2>/dev/null)$(ls "$T/dir/drafting" 2>/dev/null)"
check "the loop's polls read GitHub once each" test "$(cat "$FAKE_GH/graphql-count")" == 3
check "and no second kind of read was made" test ! -f "$FAKE_GH/lookup-count"
check "the open-list query carries the branch and the main commit" grep -q 'headRefName' "$FAKE_GH/queries"
check "a refresh is no READY: the new head has to pass CI" test "$(event_count READY)" == 0
check "the publication is recorded" grep -q "^draft-published:302:$(sha_of 302) " "$T/state"
preload 303
world "$(dr 303)"
loop 3
check "the second refresh no longer says it is the first" lacks "the first refresh"
check "the second refresh is said" test "$(event_count 'REFRESH 303 draft refreshed')" == 1
# a new head after the refresh is judged by CI like any other: green is READY, once
world "$(draft 302 "$CI_GREEN" '"sha":"'"$(sha_of 9302)"'"')"
loop 1
check "its new green head is READY through the ordinary rule" test "$(event_count 'READY 302 ')" == 1

# a source conflict: the builder, once for each head, no label
fresh0
preload 304
echo 'outcome=conflict
reason=source
what=Majik.Core/Source.cs Majik.Core/Other.cs' >"$FAKE_GH/prepare-304"
world "$(dr 304 '"body":"Built by: Codex"')"
loop 4
check "a source conflict wakes its builder, naming the files and the provider" events_are \
    "REFRESH 304 draft conflicts with main, pending 0000000 on bbbbbbb|WAKE 304 draft conflicts with main in Majik.Core/Source.cs Majik.Core/Other.cs: its builder resolves (head 0000000, built by codex)"
check "once across passes, with no label, comment or push" test "$(event_count WAKE) $(publishes)" == "1 0"
check "and the job is dropped" test "$(discards)" == 1
check "no more preparations of that head" test "$(prepares)" == 1
now_is $((1800000000 + 6 * 86400))
loop 2
check "a restart and state pruning do not repeat it or prepare again" test "$(event_count WAKE) $(prepares)" == "1 1"
now_is 1800000000
world "$(dr 304 '"sha":"'"$(sha_of 5304)"'","body":"Built by: Codex"')"
printf 'hseen:304:%s %s\n' "$(sha_of 5304)" $((NOW - 400)) >>"$T/state"
loop 3
check "a new head is prepared and wakes its builder again" test "$(event_count 'WAKE 304 ')" == 2
# A head that was reported, or refreshed, is not prepared again: a newer main makes nothing pending.
world "$(dr 304 '"sha":"'"$(sha_of 5304)"'","body":"Built by: Codex"')" "$(printf 'a%.0s' {1..40})"
loop 2
check "a newer main does not call a reported head pending again" test "$(event_count 'REFRESH 304 draft conflicts with main, pending') $(event_count 'WAKE 304 ') $(prepares)" == "2 2 2"
fresh0
preload 313
world "$(dr 313)"
loop 3
world "$(dr 313)" "$(printf 'a%.0s' {1..40})"
loop 2
check "a newer main does not call a refreshed head pending again" test "$(event_count 'REFRESH 313 draft conflicts with main, pending') $(prepares)" == "1 1"
# a long list of conflicting files is never cut in the middle of a name
for reason in source rows; do
    fresh0
    preload 314
    long=$(for i in {1..60}; do printf 'Majik.Core/Folder/ConflictingFile%02d.cs ' "$i"; done)
    printf 'outcome=conflict\nreason=%s\nwhat=%s\n' "$reason" "${long% }" >"$FAKE_GH/prepare-314"
    world "$(dr 314)"
    loop 3
    named=$(grep -F ' WAKE 314 ' "$T/dir/events" | grep -oE 'ConflictingFile[0-9]+\.cs' | grep -c .)
    more=$(sed -nE 's/.* and ([0-9]+) more: its builder resolves.*/\1/p' "$T/dir/events")
    check "$reason: long list: whole file names, and the rest counted" test "$((named + ${more:-0}))" == 60 -a "$named" -ge 20 -a "$named" -lt 60
done
# hostile text in the result is only text
fresh0
preload 305
cd "$T" || exit 1
# shellcheck disable=SC2016  # the text is hostile on purpose and must stay unexpanded
printf 'outcome=conflict\nreason=source\nwhat=a$(touch %s/PWNED)b `touch %s/PWNED2` ; touch %s/PWNED3 \007bell\x1b[31mred "q" '"'"'s'"'"'\n' "$T" "$T" "$T" >"$FAKE_GH/prepare-305"
world "$(dr 305)"
loop 3
check "a hostile file name is one line of the event and runs nothing" test "$(event_count 'WAKE 305 ')" == 1 -a ! -e "$T/PWNED" -a ! -e "$T/PWNED2" -a ! -e "$T/PWNED3"
# shellcheck disable=SC2016  # the inner shell's own $1
check "and the event has no control character" bash -c '! grep -qP "[\x00-\x08\x0b-\x1f]" "$1"' _ "$T/dir/events"
cd "$repo" || exit 1

# a regeneration the watcher cannot finish
fresh0
preload 306
printf 'outcome=conflict\nreason=regeneration\nwhat=Majik.Core.Api.Tests/DeckCoverage/deck-coverage.tsv (a regression: Burn: Bolt works -> cannot be cast)\n' >"$FAKE_GH/prepare-306"
world "$(dr 306)"
loop 3
check "a regeneration that is worse wakes the builder and says what" test "$(event_count 'WAKE 306 draft regeneration failed or cannot be done by the watcher (regeneration: Majik.Core.Api.Tests/DeckCoverage/deck-coverage.tsv (a regression: Burn: Bolt works -> cannot be cast)), its builder investigates (head 0000000)')" == 1

# a transient failure is tried again, three times, and then said
fresh0
preload 307
printf 'outcome=failed\nwhat=could not fetch main\n' >"$FAKE_GH/prepare-307"
world "$(dr 307)"
for minutes in 0 6 12; do
    now_is $((1800000000 + minutes * 60))
    world "$(dr 307)"
    shep --once
done
check "a failed preparation is tried again after 5 minutes, three times in all" test "$(prepares)" == 3
now_is $((1800000000 + 18 * 60))
world "$(dr 307)"
shep --once
check "and then its builder is told once" last_is "WAKE 307 (draft refresh failed 3 times (could not fetch main): its builder refreshes it (head 0000000))"
check "and not prepared a fourth time" test "$(prepares)" == 3
now_is 1800000000

# every way a preparation of one head can be repeated ends in one wake: nothing to merge,
# a child that dies each time, a publish that is refused each time
for how in current lost refused; do
    fresh0
    preload 308
    case $how in
        current) printf 'outcome=current\n' >"$FAKE_GH/prepare-308" ;;
        lost) : >"$FAKE_GH/prepare-nothing-308" ;;
        refused) echo 'SKIPPED 308 (the candidate is too old)' >"$FAKE_GH/publish-308" ;;
    esac
    for minutes in 0 6 12 18 24 30 36 42; do
        now_is $((1800000000 + minutes * 60))
        world "$(dr 308)"
        shep --once
    done
    check "$how: prepared three times and no more" test "$(prepares)" == 3
    check "$how: its builder is told once" test "$(grep -c '^draft-wake:308:' "$T/state")" == 1
done
# Many merges in a row: a preparation that dies is not excused by a newer main.
fresh0
preload 308
: >"$FAKE_GH/prepare-nothing-308"
for pass in 1 2 3 4 5 6; do
    now_is $((1800000000 + pass * 360))
    world "$(dr 308)" "$(printf "$pass%.0s" {1..40})"
    shep --once
done
check "lost while main moves: prepared three times and no more" test "$(prepares)" == 3
check "lost while main moves: its builder is told once" test "$(grep -c '^draft-wake:308:' "$T/state")" == 1
now_is 1800000000

# -- a preparation that is out of date is dropped, never published
for case in head hold ready closed auto review; do
    fresh0
    at_s 0 "$(dr 310)"
    at_s 180 "$(dr 310)"
    case $case in
        head) spec=$(dr 310 '"sha":"'"$(sha_of 9310)"'"') ;;
        hold) spec=$(dr 310 '"labels":["hold"]') ;;
        ready) spec='[{"n":310,"draft":false,"contexts":'"$CI_GREEN"',"mergeable":"CONFLICTING","mss":"DIRTY"}]' ;;
        closed) spec='[]' ;;
        auto) spec=$(dr 310 '"auto":true') ;;
        review) spec=$(dr 310 '"comments":["<!-- review:start --> Review started."]') ;;
    esac
    at_s 270 "$spec"
    check "$case changed while it was prepared: no publish" test "$(publishes)" == 0
    check "the job is dropped" test "$(discards)" == 1
    check "nothing was written to GitHub" only_git_work
    check "and the marker is gone" test -z "$(ls "$T/dir/drafting")"
done
# Main moves while a candidate waits. The guard can refuse it before a push.
fresh0
at_s 0 "$(dr 311)"
at_s 180 "$(dr 311)"
for _ in {1..2}; do printf 'dpub:311:%s %s\n' "$(sha_of 311)" "$((NOW - 300))"; done >>"$T/state"
echo 'SKIPPED 311 (main moved: the candidate of job x conflicts with it in Majik.Core/Source.cs)' >"$FAKE_GH/publish-311"
now_is 1800000270
world "$(dr 311)" "$new_main"
shep --once
check "the publish names the main of this poll" called " --publish d311-0000000-bbbbbbb-1800000180 311 branch-311 $(sha_of 311) $new_main"
check "a candidate that no longer merges is said, dropped and nothing is pushed" test "$(discards)" == 1
check "with the reason" has "REFRESH 311 draft refresh refused: (main moved: the candidate of job x conflicts with it in Majik.Core/Source.cs)"
rm -f "$FAKE_GH/publish-311"
now_is 1800000450
shep --once
check "the new main is a new pair: it is prepared again" test "$(prepares)" == 2
now_is 1800000570
shep --once
check "the stale candidate did not use the last push attempt" has 'REFRESH 311 draft refreshed'

fresh0
at_s 0 "$(dr 311)"
at_s 180 "$(dr 311)"
world "$(dr 311)" "$new_main"
shep --once
check "a candidate that still merges is published with the moved main checked" called " --publish d311-0000000-bbbbbbb-1800000180 311 branch-311 $(sha_of 311) $new_main"
check "it is published without rebuilding" test "$(prepares) $(publishes)" == "1 1"
# the builder pushed meanwhile: it wins, nothing is retried
fresh0
at_s 0 "$(dr 312)"
at_s 180 "$(dr 312)"
echo 'SKIPPED 312 (the branch moved: the job was made for abc)' >"$FAKE_GH/publish-312"
at_s 270 "$(dr 312)"
at_s 700 "$(dr 312)"
check "a branch that moved is refused, dropped and not retried" test "$(publishes) $(discards)" == "1 1"
# a push GitHub refused (not a rate limit) is kept and tried again, three times, then told
fresh0
at_s 0 "$(dr 313)"
at_s 180 "$(dr 313)"
echo 'SKIPPED 313 (push refused; see the local log)' >"$FAKE_GH/publish-313"
at_s 270 "$(dr 313)"
said=$OUT
at_s 300 "$(dr 313)"
check "a refused push is kept for a retry, not repeated within 5 minutes" test "$(publishes) $(discards)" == "1 0"
check "and said" test "$(grep -c '^REFRESH 313 draft refresh refused: the push was refused, tried again in 5 min (head 0000000, try 1 of 3)' <<<"$said")" == 1
at_s 570 "$(dr 313)"
at_s 870 "$(dr 313)"
check "tried again every 5 minutes, three times in all" test "$(publishes)" == 3
at_s 1200 "$(dr 313)"
check "then the builder is told, once, and the candidate dropped" last_is "WAKE 313 (draft refresh could not be pushed 3 times (head 0000000): its builder refreshes it)"
check "no fourth push" test "$(publishes) $(discards)" == "3 1"

# -- what the watcher must not touch: said once to the builder, nothing prepared
excluded() { # excluded <label> <reason> <extra fields> [main]
    fresh0
    preload 320
    world "$(dr 320 "$3")" "${@:4}"
    loop 3
    check "$1: not prepared" test "$(prepares)" == 0
    check "$1: its builder is told once, why" test "$(event_count "WAKE 320 draft conflicts with main and the watcher does not refresh it ($2)")" == 1
    check "$1: nothing written" test ! -s "$FAKE_GH/calls"
}
excluded "a fork" "from a fork" '"fork":true'
excluded "auto-merge set" "auto-merge is set" '"auto":true'
excluded "a queue entry" "it has a merge queue entry" '"queue":true'
excluded "another base" "not based on main" '"base":"release"'
excluded "a live review" "a review is live" '"comments":["<!-- review:start --> Review started."]'
excluded "a branch that looks like an option" "its branch name is not one the refresh pushes to" '"branch":"-x"'
excluded "a branch with a space" "its branch name is not one the refresh pushes to" '"branch":"a b"'
excluded "a branch with a double dot" "its branch name is not one the refresh pushes to" '"branch":"a..b"'
excluded "no main commit" "its head or the main commit is unknown" '' ''
excluded "labels not all read" "its labels were not all read" '"more_labels":true'
excluded "older comments unread" "its older comments might hold a review start" '"more_comments":true'
fresh0
preload 321
world "$(dr 321 '"labels":["needs-agent"]')"
loop 3
check "an agent has it: nothing is prepared and nothing is said" test "$(prepares) $(event_count WAKE) $(event_count REFRESH)" == "0 0 0"
fresh0
preload 322
world "$(dr 322 '"labels":["hold"]')"
loop 3
check "a held draft is its holder's: HELD at once, nothing prepared" test "$(prepares) $(event_count 'HELD 322 ')" == "0 1"
fresh0
preload 323
world "$(dr 323 '"drafted":50000,"comments":[{"body":"<!-- review:start --> Review started.","posted":60000}]')"
loop 3
check "a review that ended with the return to draft is no live review" test "$(prepares)" == 1
fresh0
preload 324
world "$(drx 324 "$CI_GREEN" '"mergeable":"MERGEABLE","mss":"CLEAN"')"
loop 3
check "a draft that does not conflict is left alone" test "$(prepares) $(event_count REFRESH) $(event_count WAKE)" == "0 0 0"

# -- one preparation at a time, one start for each pass, the oldest head first
fresh0
for n in 330 331 332 333 334 335 336 337 338 339; do preload "$n" "$((400 + (n == 333 ? 900 : 0) + (n == 339 ? 500 : 0)))"; done
world "$(echo '['; for n in 330 331 332 333 334 335 336 337 338 339; do [[ $n == 330 ]] || echo ','; dr "$n" | sed 's/^\[//; s/\]$//'; done; echo ']')"
loop 6
check "ten dirty drafts: one preparation is started for each pass" test "$(prepares)" == 6
check "and one of them is published for each pass after the first" test "$(publishes)" == 5
check "the oldest head first, then by number" test "$(grep -- ' --prepare ' "$FAKE_GH/calls" | awk '{ print $6 }' | paste -sd' ' -)" == "333 339 330 331 332 334"
check "never two at once" test "$(paste -sd' ' "$FAKE_GH/spans")" == "start 333 end 333 start 339 end 339 start 330 end 330 start 331 end 331 start 332 end 332 start 334 end 334"
check "every pass read GitHub once and nothing else" test "$(cat "$FAKE_GH/graphql-count")" == 6
check "the conflicts of all ten were said before the work" test "$(event_count 'REFRESH 3[0-9][0-9] draft conflicts')" == 10

# -- a pause: a candidate waits for the first read that works
fresh0
preload 340
world "$(dr 340)"
echo 'HTTP 429: secondary rate limit' >"$FAKE_GH/publish-stderr-340"
# shellcheck disable=SC2016  # expanded by the stand-in sleep, not here
echo 'rm -f "$FAKE_GH/publish-stderr-340"' >"$FAKE_GH/on-sleep/2"
loop 4
check "a git push that GitHub refused pauses the watcher" test "$(event_count PAUSED) $(event_count RESUMED)" == "1 1"
check "the candidate was kept and pushed once reads worked again" test "$(publishes) $(discards) $(event_count 'REFRESH 340 draft refreshed')" == "2 1 1"
check "the refused try was given back" test "$(grep -c '^dpubr:340:' "$T/state")" == 1
check "and said nothing about a failed push" test "$(event_count 'draft refresh refused')" == 0
# a poll refused while a preparation ran: nothing is published until a read works
fresh0
preload 341
world "$(dr 341)"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/3"
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/4"
refused_response "$FAKE_GH/seq/2" 403 "$SECONDARY" "retry-after: 30"
loop 4
check "a refused poll publishes nothing" test "$(event_count PAUSED)" == 1
check "and the published refresh follows RESUMED" test "$(events | tr '|' '\n' | grep -E '^(PAUSED|RESUMED|REFRESH 341 draft refreshed)' | cut -c1-6 | paste -sd, -)" == "PAUSED,RESUME,REFRES"
check "one prepare, one publish" test "$(prepares) $(publishes)" == "1 1"

# -- restarts
mkjob() { # mkjob <number> <job> [pid] — what a loop that was stopped left
    mkdir -p "$T/dir/drafting" "$T/dir/jobs/$2"
    printf '%s\n' "$2" "$(sha_of "$1")" "branch-$1" "$(printf 'b%.0s' {1..40})" "$NOW" ${3:+"$3"} >"$T/dir/drafting/$1"
}
mkresult() { # mkresult <number> <job> [key=value to replace]
    local n=$1 job=$2 sha main
    sha=$(sha_of "$n") main=$(printf 'b%.0s' {1..40})
    printf 'version\t1\njob\t%s\npr\t%s\nbranch\tbranch-%s\nhead\t%s\nmain\t%s\ntime\t%s\noutcome\tprepared\nkind\trefreshed\nreason\t-\ncandidate\t%s\nfiles\t-\nwhat\t-\n' \
        "$job" "$n" "$n" "$sha" "$main" "$NOW" "$(printf 'c%.0s' {1..40})" >"$T/dir/jobs/$job/result"
}
fresh0
preload 350
world "$(dr 350)"
mkdir -p "$T/dir"
mkjob 350 job-done
mkresult 350 job-done
loop 1
check "a job a stopped loop finished is published by the next one" test "$(publishes) $(prepares)" == "1 0"
check "and said" test "$(event_count 'REFRESH 350 draft refreshed')" == 1
fresh0
mkjob 350 job-push-accepted
mkresult 350 job-push-accepted
printf 'dpub:350:%s %s\n' "$(sha_of 350)" "$NOW" >>"$T/state"
world "$(dr 350 '"sha":"cccccccccccccccccccccccccccccccccccccccc","mergeable":"MERGEABLE","mss":"CLEAN"')"
loop 2
check "a later snapshot can confirm a push after the previous writer died" test "$(event_count 'REFRESH 350 draft refreshed') $(publishes)" == "1 0"
check "the recovered publication is recorded and the job cleaned" test "$(discards)" == 1 -a ! -e "$T/dir/drafting/350"
fresh0
mkjob 350 job-push-unknown
mkresult 350 job-push-unknown
: >"$FAKE_GH/publish-350"
world "$(dr 350)"
loop 1
check "a push with no answer keeps its candidate until the next read" test "$(publishes) $(discards)" == "1 0"
world "$(dr 350 '"sha":"cccccccccccccccccccccccccccccccccccccccc","mergeable":"MERGEABLE","mss":"CLEAN"')"
loop 1
check "the saved candidate confirms an ambiguous push without a second push" test "$(event_count 'REFRESH 350 draft refreshed') $(publishes) $(discards)" == "1 1 1"
fresh0
mkjob 350 job-old-conflict
mkresult 350 job-old-conflict
sed -i 's/^outcome\t.*/outcome\tconflict/; s/^reason\t.*/reason\tsource/; s/^what\t.*/what\tMajik.Core\/Source.cs/' "$T/dir/jobs/job-old-conflict/result"
world "$(dr 350)" "$new_main"
loop 1
check "a conflict against superseded main does not wake the builder" test "$(event_count 'WAKE 350 ') $(discards)" == "0 1"
check "the attempt on superseded main is given back" grep -qF "dresume:350:$(sha_of 350):$old_main " "$T/state"
fresh0
preload 351
world "$(dr 351)"
mkjob 351 job-killed
loop 2
check "a job whose child died with no result is dropped, and its try is not counted" test "$(count_calls ' --discard job-killed') $(grep -c '^dresume:351:' "$T/state")" == "1 1"
check "it is said" test "$(event_count 'REFRESH 351 draft refresh discarded: the preparation ended without a usable result')" == 1
check "and the draft is prepared again" test "$(prepares)" == 1
fresh0
preload 352
world "$(dr 352)"
mkjob 352 job-bad
mkresult 352 job-bad
echo 'extra	key' >>"$T/dir/jobs/job-bad/result"
loop 1
check "a result with a key that is not one is dropped, not published" test "$(publishes) $(discards)" == "0 1"
for key in pr branch head main; do
    fresh0
    preload 353
    world "$(dr 353)"
    mkjob 353 job-other
    mkresult 353 job-other
    sed -i "s/^$key\t.*/$key\tother-value/" "$T/dir/jobs/job-other/result"
    loop 1
    check "a result for another $key is dropped, not published" test "$(publishes) $(discards)" == "0 1"
done
fresh0
preload 354
world "$(dr 354)"
# It runs until the last wait, not for a fixed time: the stop waits for it.
rm -f "$FAKE_GH/release"
# shellcheck disable=SC2016  # the child expands it
background bash -c 'until [[ -e $FAKE_GH/release ]]; do ((SECONDS < 45)) || exit 1; sleep 0.1; done' pr-refresh
live_child=$LOOP_PID
mkjob 354 job-live "$live_child"
: >"$FAKE_GH/no-child-wait"
mkdir -p "$FAKE_GH/on-sleep"
# shellcheck disable=SC2016  # the stand-in sleep expands it
echo ': >"$FAKE_GH/release"' >"$FAKE_GH/on-sleep/3"
loop 3
check "a job whose child still runs is waited for: no second preparation, no publish" test "$(prepares) $(publishes) $(discards)" == "0 0 0"
reap "$live_child"
check "the live draft worker saw its release before timing out" test "$CODE" == 0
# a pass limited to another pull request leaves a finished job alone
fresh0
preload 356
world "$(dr 356)"
mkjob 356 job-kept
mkresult 356 job-kept
shep --once 999
check "a pass of another pull request neither publishes nor drops the job" test "$(publishes) $(discards)" == "0 0"
check "and its marker stays" test -f "$T/dir/drafting/356"
# --wake-on-merge alone limits nothing: the watcher runs with numbers to be told about
fresh0
preload 359
world "$(dr 359)"
mkjob 359 job-watched
mkresult 359 job-watched
looked 999 OPEN
shep --once --wake-on-merge 999
check "with a --wake-on-merge number, another draft's finished job is still published" test "$(publishes)" == 1
# a stop that arrives during a pass starts no further preparation
fresh0
preload 357
preload 358
mkjob 357 job-first
mkresult 357 job-first
: >"$FAKE_GH/publish-stops-357"
world "$(echo '['; dr 357 | sed 's/^\[//; s/\]$//'; echo ','; dr 358 | sed 's/^\[//; s/\]$//'; echo ']')"
loop 3
check "the publish of the first went through" test "$(publishes)" == 1
check "and after the stop no preparation of the second starts" test "$(prepares)" == 0
fresh0
mkdir -p "$T/dir/jobs/orphan"
world '[]'
loop 1
check "a job folder nothing records is dropped" called " --discard orphan"
# a stop drains the preparation that runs, publishes nothing, and the next loop publishes it
fresh0
preload 355
world "$(dr 355)"
echo 2 >"$FAKE_GH/prepare-delay-355"
: >"$FAKE_GH/no-child-wait"
loop 1
check "a stop waits for the preparation and ends the loop (exit 130)" test "$CODE" == 130
job_dirs=("$T"/dir/jobs/*/)
check "its result is there" test -f "${job_dirs[0]}result"
check "nothing was published on the way out" test "$(publishes)" == 0
check "the marker stays for the next loop" test -f "$T/dir/drafting/355"
rm -f "$FAKE_GH/no-child-wait" "$FAKE_GH/stop-after" "$FAKE_GH/naps"
loop 1
check "the next loop publishes it" test "$(publishes) $(event_count 'REFRESH 355 draft refreshed')" == "1 1"

# A refusal during draft publish used to abort the pass before approved work.
fresh0
preload 363
mkjob 363 job-approval-order
mkresult 363 job-approval-order
echo 'HTTP 429: secondary rate limit' >"$FAKE_GH/publish-stderr-363"
world "[$(dr 363 | sed 's/^\[//; s/\]$//'),$(apr 364 | sed 's/^\[//; s/\]$//')]"
loop 1
check "an approved head is enqueued before a refusal can pause draft publication" \
    test "$(sed -n '/^pr merge\| --publish /p' "$FAKE_GH/calls" | head -1 | cut -d' ' -f1-3)" == "pr merge 364"

# A never-finishing draft worker cannot hold shutdown or leave its subprocesses
# and partial job behind. Use the real Windows/POSIX supervisor around the stub.
fresh0
preload 358
world "$(dr 358)"
: >"$FAKE_GH/prepare-hang-358"
: >"$FAKE_GH/no-child-wait"
SHEPHERD_DRAFT_TIMEOUT=3 loop 1
check "a timed out preparation ends a graceful stop" test "$CODE" == 130
check "the timeout cleans the partial job and marker without publishing" test "$(discards) $(publishes)" == "1 0" -a ! -e "$T/dir/drafting/358"
check "the worker deadline, not the fixture's natural end, stopped the process tree" grep -q 'preparation exceeded 3 seconds' "$T/dir/logs/draft-358.log"
check "the timed out worker started a grandchild" test -s "$FAKE_GH/prepare-grandchild"
grandchild_gone() {
    local pid stat
    read -r pid <"$1" || return 1
    stat=/proc/$pid/stat
    for _ in {1..20}; do
        kill -0 "$pid" 2>/dev/null || return 0
        [[ -r $stat ]] && [[ $(cut -d' ' -f3 "$stat") == Z ]] && return 0
        sleep 0.1
    done
    return 1
}
check "the grandchild is gone too" grandchild_gone "$FAKE_GH/prepare-grandchild"

# Defer legacy work while a draft is preparing, then run it when the slot is free.
fresh0
preload 359
world '[{"n":359,"draft":true,"mergeable":"CONFLICTING","contexts":'"$CI_GREEN"'},
        {"n":360,"auto":true,"contexts":'"$CI_RED"'}]'
echo 'REFRESHED 360 (done)' >"$FAKE_GH/refresh-360"
echo 2 >"$FAKE_GH/prepare-delay-359"
: >"$FAKE_GH/no-child-wait"
loop 1
check "legacy and draft refreshes do not start in the same pass" uncalled 'refresh --rerun-flaky 360'
loop 3
check "the deferred legacy action runs after the draft finishes" called 'refresh --rerun-flaky 360'

# An older draft that failed does not keep its place ahead of one still waiting,
# even on a new base where the old retry counters no longer apply.
fresh0
preload 361 600
preload 362 500
world '[{"n":361,"draft":true,"mergeable":"CONFLICTING"},
        {"n":362,"draft":true,"mergeable":"CONFLICTING"}]'
echo 'outcome=failed
what=transport' >"$FAKE_GH/prepare-361"
loop 1
now_is $((NOW + 90))
world '[{"n":361,"draft":true,"mergeable":"CONFLICTING"},
        {"n":362,"draft":true,"mergeable":"CONFLICTING"}]' "$new_main"
loop 1
check "a retry after main moves goes behind the draft that was waiting" test "$(grep '^start ' "$FAKE_GH/spans" | paste -sd' ' -)" == "start 361 start 362"

# -- a held pull request: the holder's, said at once, and a push to it is told
fresh0
world '[{"n":400,"labels":["hold"]}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[{"n":400,"sha":"beef","labels":["hold"]}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
world '[{"n":400,"sha":"cafe","labels":["hold"],"mergeable":"CONFLICTING"}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/3"
loop 3
check "a new head of a held pull request wakes the holder: notify the reviewer" test "$(event_count 'WAKE 400 held head changed 0000000 -> beef, notify reviewer and review again')" == 1
check "a new head that conflicts is one HELD, not a second message" test "$(event_count 'HELD 400 ')" == 1 -a "$(event_count 'WAKE 400 held head changed beef -> cafe')" == 0
check "the first sight of a held pull request is no change" test "$(event_count 'WAKE 400 held head changed')" == 1
fresh0
world '[{"n":401,"draft":true,"contexts":'"$CI_GREEN"',"labels":["hold"]}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/1"
world '[{"n":401,"draft":true,"sha":"beef","contexts":'"$CI_GREEN"',"labels":["hold"]}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/2"
world '[{"n":401,"draft":true,"sha":"cafe","contexts":'"$CI_GREEN"'}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/3"
world '[{"n":401,"draft":true,"sha":"dead","contexts":'"$CI_GREEN"',"labels":["hold"]}]'
cp "$FAKE_GH/graphql.json" "$FAKE_GH/seq/4"
loop 4
check "a held draft's new head wakes the holder too" test "$(event_count 'WAKE 401 held head changed 0000000 -> beef')" == 1
check "a hold that was taken off and put on again is a new hold: no change is claimed" test "$(event_count 'WAKE 401 held head changed')" == 1
fresh0
world '[{"n":406,"labels":["hold"],"comments":[["<!-- review:start --> Review.",30]]},
        {"n":407,"labels":["hold"],"labelled":[["hold",60]],"comments":[["<!-- review:start --> Earlier review.",90]]}]'
loop 1
world '[{"n":406,"sha":"beef","labels":["hold"],"more_comments":true},
        {"n":407,"sha":"beef","labels":["hold"],"labelled":[["hold",60]],"comments":[["<!-- review:start --> Earlier review.",90]]}]'
loop 1
check "a remembered live review suppresses a held head-change wake" test "$(event_count 'WAKE 406 held head changed')" == 0
check "a review start older than this hold leaves the head-change wake on" test "$(event_count 'WAKE 407 held head changed')" == 1
fresh0
# 408: declined; 409: stalled; 410: approved, then pushed; 411: pushed and approved between two polls
new_head=beefbeefbeefbeefbeefbeefbeefbeefbeefbeef
held_reviews() { # <sha or ''> <approval of 410> <approval of 411>
    local sha=${1:+'"sha":"'$1'",'}
    echo '[{"n":408,'"$sha"'"labels":["hold"],"comments":[["<!-- review:start --> Review.",600],["Changes required.",300]]},
           {"n":409,'"$sha"'"labels":["hold"],"comments":[["<!-- review:start --> Review.",7300]]},
           {"n":410,'"$sha"'"labels":["hold"],"comments":[["<!-- review:start --> Review.",600]'"$2"']},
           {"n":411,'"$sha"'"labels":["hold"],"contexts":'"$CI_RUNNING"',"comments":[["<!-- review:start --> Review.",600]'"$3"']}]'
}
world "$(held_reviews '' '' '')"
loop 1
world "$(held_reviews "$new_head" ',["<!-- review:approved '"$(sha_of 410)"' -->",-10]' ',["<!-- review:approved '"$new_head"' -->",-10]')"
loop 1
check "a comment after the review start ends it: the head-change wake comes" test "$(event_count 'WAKE 408 held head changed')" == 1
check "a review start older than the review wait is stale: the wake comes" test "$(event_count 'WAKE 409 held head changed')" == 1
check "a push after the approval wakes" test "$(event_count 'WAKE 410 held head changed')" == 1
check "a new head that is already approved asks for no new review" test "$(event_count 'WAKE 411 held head changed')" == 0
# the quiet time of a held pull request
fresh0
world '[{"n":402,"labels":["hold"],"comments":[{"body":"<!-- review:start --> Second review.","posted":30,"assoc":"CONTRIBUTOR"}]}]'
shep --once
now_is $((1800000000 + 46 * 60))
shep --once
now_is $((1800000000 + 47 * 60))
shep --once
check "a review start by an untrusted account does not stretch the wait to two hours" last_is "WAKE 402 (hold, no activity for 47 min)"
now_is 1800000000
fresh0
world '[{"n":403,"labels":["hold"],"labelled":[["hold",60]],"comments":[{"body":"<!-- review:start --> Earlier review.","posted":100000}]}]'
shep --once
now_is $((1800000000 + 46 * 60))
shep --once
now_is $((1800000000 + 47 * 60))
shep --once
check "a review start from before this hold does not stretch the wait" last_is "WAKE 403 (hold, no activity for 47 min)"
now_is 1800000000
fresh0
base=1800000000
held404() { world '[{"n":404,"labels":["hold"],"comments":[{"body":"<!-- review:start --> Review.","posted":'"$((NOW - base + 30))"'}'"${1:+,$1}"']}]'; }
held404
shep --once
now_is $((base + 125 * 60))
held404
shep --once
check "a held live review is due after 120 quiet minutes: the wake waits for the next pass" last_is QUIET
now_is $((base + 126 * 60))
held404 '["Still looking at the generator output.",30]'
shep --once
check "a comment posted since cancels the due wake" last_is QUIET
now_is $((base + 127 * 60))
held404 '["Still looking at the generator output.",90]'
shep --once
check "and it stays quiet while the comments are recent" last_is QUIET
fresh0
world '[{"n":405,"labels":["hold"],"comments":[{"body":"<!-- review:start --> Review.","posted":30}]}]'
shep --once
for minutes in 50 51; do
    now_is $((base + minutes * 60))
    world '[{"n":405,"labels":["hold"],"more_comments":true,"comments":[["a later comment",'"$((minutes * 60))"']]}]'
    shep --once
    check "a review start that scrolled out of the comments read is remembered: quiet at $minutes minutes" last_is QUIET
done
now_is $((base + 121 * 60))
shep --once
now_is $((base + 122 * 60))
shep --once
check "and it wakes after the two hours" last_is "WAKE 405 (hold, no activity for 122 min)"
now_is 1800000000

# ---- failed required checks write RED (majik#6369, majik#6394) --------------------------------------

# A check is [name, status, conclusion, seconds before the base time it completed]; the
# base time is 1800000000, and a negative number is that long after it.
red_checks() { # red_checks <core> <api> <bot> [build-test] [more...] — a result, or RUNNING
    local out='["dco","COMPLETED","SUCCESS",0]' name result
    for name in "core-tests (engine)" "api-tests (rest)" "bot-server-gate (gate)" build-test; do
        result=${1:-}
        (($# == 0)) || shift
        case $result in
            '') ;;
            RUNNING) out+=',["'"$name"'","IN_PROGRESS",""]' ;;
            *:*) out+=',["'"$name"'","COMPLETED","'"${result%:*}"'",'"${result#*:}"']' ;;
            *) out+=',["'"$name"'","COMPLETED","'"$result"'",0]' ;;
        esac
    done
    for result in "$@"; do out+=",$result"; done
    echo "[$out]"
}
RED_ALL=$(red_checks FAILURE SUCCESS FAILURE FAILURE '["security/snyk","COMPLETED","FAILURE",0]')
RED_SHARD=$(red_checks FAILURE RUNNING SUCCESS)
JOBS='bot-server-gate (gate), build-test, core-tests (engine) (0000000); built by unknown'
# red_pass <seconds after the base time> <spec> [args] — one pass of a loop then
red_pass() {
    local seconds=$1 spec=$2
    shift 2
    now_is 1800000000
    world "$spec"
    now_is $((1800000000 + seconds))
    loop 1 "$@"
}

fresh
red_pass 0 "$(draft 500 "$RED_ALL")"
check "a red draft with every check finished: RED at once, its required jobs named" events_are "RED 500 $JOBS"
check "the event has a UTC timestamp and exactly the pass's reason" grep -Fxq \
    "$(date -u -d @1800000000 +%Y-%m-%dT%H:%M:%SZ) RED 500 $JOBS" "$T/dir/events"
check "nothing is written to GitHub for it" test ! -s "$FAKE_GH/calls"
check "it prints the same line in the pass" has "500 RED $JOBS"
check "from the one open-list query, which asks when each check ended" test "$(cat "$FAKE_GH/graphql-count") $(grep -c 'name status conclusion completedAt' "$FAKE_GH/queries")" == "1 1"
red_pass 90 "$(draft 500 "$RED_ALL")"
red_pass $((6 * 86400)) "$(draft 500 "$RED_ALL")"
check "no second RED for the head: not after a restart, nor after the state is pruned" test "$(event_count 'RED 500 ')" == 1
red_pass 90 "$(draft 500 "$RED_ALL" '"sha":"beef123456","body":"Built by: Codex"')"
check "a new push that is red is said again, with the builder" has "RED 500 bot-server-gate (gate), build-test, core-tests (engine) (beef123); built by codex"
check "and only then" test "$(event_count 'RED 500 ')" == 2

fresh
world "$(draft 501 "$RED_ALL")"
shep --once
check "--once wakes for it" last_is "WAKE 501 ($JOBS)"
shep --once
check "once" last_is "QUIET"
fresh
world "$(draft 501 "$RED_ALL")"
shep --once --dry-run
check "a dry run says it" has "501 RED $JOBS"
check "and records and writes nothing" test ! -s "$T/state" -a ! -e "$T/dir/events" -a ! -s "$FAKE_GH/calls"

# -- a shard still runs: ten minutes from the first failure
fresh
for seconds in 0 90 599; do red_pass $seconds "$(draft 502 "$RED_SHARD")"; done
check "a shard still running: no RED for 599 s" events_are ""
red_pass 600 "$(draft 502 "$RED_SHARD")"
check "RED at ten minutes, without waiting for the shard" events_are "RED 502 core-tests (engine) (0000000); built by unknown"
fresh
red_pass 600 "$(draft 503 "$(red_checks FAILURE RUNNING FAILURE:-300)")"
check "the ten minutes run from the first failure, not the latest" events_are \
    "RED 503 bot-server-gate (gate), core-tests (engine) (0000000); built by unknown"
fresh
red_pass 30 "$(draft 504 "$(red_checks FAILURE SUCCESS SUCCESS FAILURE)")"
check "all finished 30 s after the failure: RED then" test "$(event_count 'RED 504 ')" == 1
fresh
DCO_ONLY='[["dco","COMPLETED","FAILURE",0]]'
red_pass 60 "$(draft 505 "$DCO_ONLY")"
check "dco failed before CI reported anything: not yet all finished" events_are ""
red_pass 600 "$(draft 505 "$DCO_ONLY")"
check "and after ten minutes it is said" events_are "RED 505 dco (0000000); built by unknown"
fresh
spec=$(draft 505 '[["build-test","COMPLETED","FAILURE",0]]')
red_pass 599 "$spec"
check "build-test failed before dco reported anything: not yet all finished" events_are ""
red_pass 600 "$spec"
check "the deadline applies with dco absent" events_are "RED 505 build-test (0000000); built by unknown"
fresh
spec=$(draft 505 "$(red_checks SUCCESS SUCCESS SUCCESS SUCCESS)" '"statuses":[["DCO","ERROR",0]]')
red_pass 0 "$spec"
check "a failed status context counts too" events_are "RED 505 DCO (0000000); built by unknown"
fresh
spec=$(draft 505 "$(red_checks SUCCESS RUNNING SUCCESS)" '"statuses":[["DCO","FAILURE",0]]')
red_pass 599 "$spec"
check "a status context is timed from when it was made: not at 599 s" events_are ""
red_pass 600 "$spec"
check "and at ten minutes" events_are "RED 505 DCO (0000000); built by unknown"
fresh
spec=$(draft 506 "$(red_checks FAILURE SUCCESS SUCCESS FAILURE)" '"more_checks":true')
red_pass 60 "$spec"
check "checks not all read: they cannot be called finished" events_are ""
red_pass 600 "$spec"
check "but a failure among them is still said after ten minutes" test "$(event_count 'RED 506 ')" == 1

# -- what is not RED
for what in "$(red_checks SUCCESS SUCCESS SUCCESS SUCCESS '["security/snyk","COMPLETED","FAILURE",0]')" \
    "$(red_checks CANCELLED CANCELLED SUCCESS)" \
    "$(red_checks RUNNING RUNNING RUNNING FAILURE)" \
    "$(red_checks SUCCESS SUCCESS SUCCESS SUCCESS '["client-contract","COMPLETED","FAILURE",0]')" \
    "$(red_checks SUCCESS SUCCESS SUCCESS RUNNING '["client-contract","COMPLETED","FAILURE",0]')"; do
    fresh
    red_pass 700 "$(draft 507 "$what")"
    check "no RED (optional only, cancelled, a superseded run's build-test, client contract only): ${what:30:90}" test "$(event_count 'RED ')" == 0
done
fresh
red_pass 0 "$(draft 507 "$RED_ALL" '"check_sha":"previous"')"
check "checks of an earlier head are not this head's" events_are ""
fresh
world "$(draft 507 "$(red_checks SUCCESS SUCCESS SUCCESS SUCCESS)" '"sha":"beef123456"')"
mv "$FAKE_GH/graphql.json" "$FAKE_GH/next-open"
world "$(draft 507 "$RED_ALL")"
loop 2
check "a push just after the read leaves the event tied to the head that failed" test \
    "$(event_count 'RED 507 .* (0000000)') $(event_count 'RED 507 .* (beef123)')" == "1 0"
check "each pass still makes one read" test "$(cat "$FAKE_GH/graphql-count")" == 2
fresh
red_pass 0 "$(draft 508 "$(red_checks CANCELLED SUCCESS SUCCESS FAILURE)")"
check "a cancelled leg (time limit) that fails build-test is red" events_are "RED 508 build-test (0000000); built by unknown"
fresh
spec=$(draft 508 '[["dco","COMPLETED","SUCCESS"]]' \
    '"ci_runs":[[1,"CANCELLED",1000,[["core-tests (engine)","COMPLETED","FAILURE",900],["build-test","COMPLETED","FAILURE",800]]]]')
red_pass 700 "$spec"
check "a cancelled workflow's earlier failures do not emit RED" test "$(event_count 'RED ')" == 0
fresh
red_pass 0 "$(draft 509 "$(red_checks SUCCESS SUCCESS SUCCESS FAILURE '["client-contract","COMPLETED","FAILURE",0]')")"
check "with a required check red, a red client contract is named with it, and has no wake of its own" events_are \
    "RED 509 build-test, client-contract (0000000); built by unknown"

# -- a re-run of the failure
fresh
red_pass 0 "$(draft 510 "$RED_SHARD")"
red_pass 300 "$(draft 510 "$(red_checks RUNNING RUNNING SUCCESS)")"
red_pass 700 "$(draft 510 "$(red_checks RUNNING RUNNING SUCCESS)")"
red_pass 800 "$(draft 510 "$(red_checks SUCCESS SUCCESS SUCCESS SUCCESS)")"
check "a failure that a re-run cleared is never said" test "$(event_count 'RED ')" == 0
fresh
red_pass 0 "$(draft 511 "$RED_SHARD")"
AGAIN=$(red_checks FAILURE:-400 RUNNING SUCCESS)
red_pass 700 "$(draft 511 "$AGAIN")"
check "still red after the re-run: the ten minutes run from the new failure" events_are ""
red_pass 1000 "$(draft 511 "$AGAIN")"
check "and then it is said" test "$(event_count 'RED 511 ')" == 1

# GitHub can show checks from two workflows on a reopened PR, or jobs left
# over from a previous attempt while a failed job is rerun in the same suite.
OLD_CI='[1,"FAILURE",1200,[["core-tests (retired leg)","COMPLETED","FAILURE",10],["core-tests (engine)","COMPLETED","FAILURE",10],["build-test","COMPLETED","FAILURE",10]]]'
NEW_CI='[2,"SUCCESS",1000,[["core-tests (engine)","COMPLETED","SUCCESS",900],["build-test","COMPLETED","SUCCESS",800]]]'
# -- a leg its time limit ended is named as a time limit, not as a test failure
HOSTED='The job has exceeded the maximum execution time of 12m0s'
GUARDS_NOTE='guards-core exceeded the build and test deadline. This is a timeout, not a test failure.'
served() { mkdir -p "$FAKE_GH/get"; printf '%s\n' "$2" >"$FAKE_GH/get/$1-annotations"; printf '%b\n' "${3-}" >"$FAKE_GH/get/$1-logs"; }
leg() { echo '["'"$1"'","COMPLETED","'"$2"'",0,"'"$3"'"]'; } # leg <name> <conclusion> <job id>
CUT=$(leg "core-tests (card-data)" CANCELLED 901)
PASSED_LOG='2026-12-15T09:00:00.0Z   Passed Engine.Tests.Works [1 ms]'
cut_pass() { # cut_pass <number> <annotation> <log> <spec>
    fresh
    served 901 "$2" "$3"
    red_pass 0 "$4"
}
ONLY_CUT=$(red_checks SUCCESS SUCCESS SUCCESS FAILURE "$CUT")
TAIL='(0000000); built by unknown'
cut_pass 520 "$HOSTED" "$PASSED_LOG" "$(draft 520 "$ONLY_CUT")"
check "a leg cancelled at its limit after its tests passed is a time limit" events_are \
    "RED 520 build-test $TAIL; time limit, no test failed: core-tests (card-data)"
check "from its annotation and its log" called "GET repos/Majik-Gaming/majik/actions/jobs/901/logs"
loop 1
check "read once for the head" test "$(count_calls check-runs/901/annotations)" == 1
cut_pass 521 "$HOSTED" '2026-12-15T09:00:00.0Z \033[31m  Failed Engine.Tests.Activates [3 s]\033[0m\r' "$(draft 521 "$ONLY_CUT")"
check "a failed test before the limit is said as a test failure" events_are \
    "RED 521 build-test $TAIL; a test failed before the time limit: core-tests (card-data)"
cut_pass 522 "$HOSTED" "$PASSED_LOG" "$(draft 522 "$(red_checks FAILURE SUCCESS SUCCESS FAILURE "$CUT")")"
check "beside a failed leg, the cancelled one is named too" events_are \
    "RED 522 build-test, core-tests (engine) $TAIL; time limit, no test failed: core-tests (card-data)"
# GitHub may give the whole run as cancelled when a job hit its limit.
limit_run_cancelled='[{"n":523,"draft":true,"ci_runs":[[1,"CANCELLED",0,[["build-test","COMPLETED","FAILURE",0],'"$CUT"']]],"contexts":[["dco","COMPLETED","SUCCESS",0]]}]'
cut_pass 523 "$HOSTED" "$PASSED_LOG" "$limit_run_cancelled"
check "a run GitHub calls cancelled, with a leg at its limit, is said" events_are \
    "RED 523 build-test $TAIL; time limit, no test failed: core-tests (card-data)"
cut_pass 524 'The run was canceled by @someone.' "$PASSED_LOG" "${limit_run_cancelled//523/524}"
check "a run cancelled by hand is not red" events_are ""
loop 1
check "and is not read again" test "$(count_calls check-runs/901/annotations)" == 1
fresh
red_pass 0 "${limit_run_cancelled//523/525}"
check "an unread annotation says nothing yet" events_are ""
loop 1
check "and is read again" test "$(count_calls check-runs/901/annotations)" == 2
served 901 "$HOSTED" "$PASSED_LOG"
loop 1
check "and said once it is read" test "$(event_count 'RED 525 ')" == 1
fresh
served 902 "$GUARDS_NOTE" "$PASSED_LOG"
red_pass 0 "$(draft 526 "$(red_checks SUCCESS SUCCESS SUCCESS FAILURE "$(leg "bot-server-gate (guards-core)" FAILURE 902)")")"
check "a guards leg at its own deadline is named as a time limit" events_are \
    "RED 526 bot-server-gate (guards-core), build-test $TAIL; time limit, no test failed: bot-server-gate (guards-core)"
fresh
served 901 "$HOSTED"
rm "$FAKE_GH/get/901-logs"
red_pass 0 "${limit_run_cancelled//523/527}"
check "a leg at its limit whose log cannot be read says so" events_are \
    "RED 527 build-test $TAIL; time limit, log not read: core-tests (card-data)"

# ---- current checks on pull requests out of draft (majik#6405) ---------------------

HANDOFF_CHECKS='[["dco","COMPLETED","SUCCESS"],["client-contract","COMPLETED","SUCCESS"]]'
for runs in "$OLD_CI,$NEW_CI" "$NEW_CI,$OLD_CI"; do
    fresh
    ready_prs='[{"n":530,"contexts":'"$CI_GREEN"'},{"n":531,"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$runs"']},'
    watched_pr='{"n":532,"auto":true,"updated":300,"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$runs"']},'
    reviewed_pr='{"n":533,"started":true,"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$runs"']},'
    approval_pr=$(apr 534 '"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$runs"']')
    world "$ready_prs$watched_pr$reviewed_pr${approval_pr:1}"
    loop 1
    check "control and reopened pull requests both get READY" test "$(event_count 'READY 53[01] ')" == 2
    check "a watched green run does not retry superseded failures" has "532 WAITING (green; auto-merge on, not queued yet)"
    check "a watched green run does not call refresh" uncalled "refresh --rerun-flaky 532"
    check "a reviewed green run with no merge request is UNQUEUED" has "533 UNQUEUED"
    check "an approved green run enqueues despite superseded failures" called "pr merge 534$MERGE_CALL $(sha_of 534)"
    check "all five pull requests share one batched read" test "$(cat "$FAKE_GH/graphql-count")" == 1
done

FIRST_ATTEMPT='["core-tests (engine)","COMPLETED","FAILURE",900,1000],["build-test","COMPLETED","FAILURE",800,850]'
PASSED_RETRY='["core-tests (engine)","COMPLETED","SUCCESS",500,600],["build-test","COMPLETED","SUCCESS",400,450]'
for jobs in "$FIRST_ATTEMPT,$PASSED_RETRY" "$PASSED_RETRY,$FIRST_ATTEMPT"; do
    fresh
    world "$(apr 535 '"contexts":'"$HANDOFF_CHECKS"',"ci_runs":[[1,"SUCCESS",1100,['"$jobs"']]]')"
    shep --once
    check "a passed job retry in the same workflow run can enqueue in either order" called "pr merge 535$MERGE_CALL $(sha_of 535)"
done

PASSED_FIRST='["core-tests (engine)","COMPLETED","SUCCESS",900,1000],["build-test","COMPLETED","SUCCESS",800,850]'
for retry in '["core-tests (engine)","QUEUED",null]' \
    '["core-tests (engine)","COMPLETED","SUCCESS",500,600]' \
    '["core-tests (engine)","COMPLETED","CANCELLED",500,600]' \
    '["core-tests (engine)","COMPLETED","FAILURE",500,600]'; do
    fresh
    # The older result comes last and the aggregate has yet to catch up.
    run='[1,null,1100,['"$retry,$PASSED_FIRST"']]'
    approval_pr=$(apr 536 '"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$run"']')
    world '[{"n":537,"auto":true,"updated":300,"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$run"']},'"${approval_pr:1}"
    shep --once
    check "a retry without a current green aggregate blocks enqueue ($retry)" no_merge
    case $retry in
        *QUEUED*) check "a watched queued retry stays running" has "537 WAITING (running: core-tests (engine))" ;;
        *FAILURE*) check "a watched current failure still refreshes" called "refresh --rerun-flaky 537" ;;
        *) check "a finished retry waits for a new build-test" has "537 WAITING (CI jobs done, waiting for build-test" ;;
    esac
done

# A run that has just started has no build-test yet: the older green one is not its result.
OLD_GREEN='[1,"SUCCESS",1200,[["core-tests (engine)","COMPLETED","SUCCESS",900],["build-test","COMPLETED","SUCCESS",800]]]'
STARTING='[2,null,300,[["core-tests (engine)","QUEUED",null]]]'
for runs in "$OLD_GREEN,$STARTING" "$STARTING,$OLD_GREEN"; do
    fresh
    approval_pr=$(apr 538 '"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$runs"']')
    world '[{"n":539,"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$runs"']},'"${approval_pr:1}"
    loop 1
    check "an older green build-test does not make a starting run READY" test "$(event_count 'READY ')" == 0
    check "nor enqueue it" no_merge
done

# Two workflows may name a job alike: each keeps its own result.
CI_PASSED='[2,"SUCCESS",1000,[["core-tests (engine)","COMPLETED","SUCCESS",900],["build-test","COMPLETED","SUCCESS",800]],"CI"]'
LINT_RED='[5,"FAILURE",1200,[["lint","COMPLETED","FAILURE",900]],"Lint"]'
LINT_GREEN='[7,"SUCCESS",1000,[["lint","COMPLETED","SUCCESS",500]],"Docs"]'
for runs in "$CI_PASSED,$LINT_RED,$LINT_GREEN" "$LINT_GREEN,$LINT_RED,$CI_PASSED"; do
    fresh
    world "$(apr 540 '"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$runs"']')"
    shep --once
    check "another workflow's green job does not hide a red one of the same name" has "checks failed on the approved head: lint"
    check "so the approved head is not enqueued" no_merge
    check "the poll reads each run's workflow" grep -qF 'workflowRun { url runNumber event workflow { name resourcePath } }' "$FAKE_GH/queries"
done

# Two attempts with the same times: the failed one counts, whichever the list has first.
TIED_RED='[3,"FAILURE",1000,[["lint","COMPLETED","FAILURE",500]],"Lint"]'
TIED_GREEN='[4,"SUCCESS",1000,[["lint","COMPLETED","SUCCESS",500]],"Lint"]'
for runs in "$TIED_RED,$TIED_GREEN" "$TIED_GREEN,$TIED_RED"; do
    fresh
    world "$(apr 543 '"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$CI_PASSED,$runs"']')"
    shep --once
    check "attempts that times cannot tell apart keep the failed one" has "checks failed on the approved head: lint"
    check "and do not enqueue" no_merge
done

# Another workflow's run number says nothing about CI's runs.
NIGHTLY='[900,"SUCCESS",1000,[["core-tests (nightly)","COMPLETED","SUCCESS",500]],"Nightly"]'
CI_FAILED='[2,"FAILURE",1100,[["core-tests (engine)","COMPLETED","FAILURE",900],["build-test","COMPLETED","FAILURE",800]],"CI"]'
fresh
world '[{"n":541,"auto":true,"updated":300,"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$CI_FAILED,$NIGHTLY"']}]'
shep --once
check "a higher run number elsewhere does not drop CI's failed jobs" called "refresh --rerun-flaky 541"
fresh
world "$(apr 542 '"contexts":'"$HANDOFF_CHECKS"',"ci_runs":['"$CI_PASSED,$NIGHTLY"']')"
shep --once
check "another workflow's later job does not discard CI's build-test" called "pr merge 542$MERGE_CALL $(sha_of 542)"

# ---- current checks on drafts -----------------------------------------------------

for runs in "$OLD_CI,$NEW_CI" "$NEW_CI,$OLD_CI"; do
    fresh
    red_pass 700 "$(draft 522 '[["dco","COMPLETED","SUCCESS"]]' "\"ci_runs\":[$runs]")"
    check "a later green CI run on the same head supersedes old failed checks in either order" events_are \
        "READY 522 draft is green: ready for review (0000000); $UNSAID"
done
fresh
NEW_CI='[2,null,100,[["core-tests (engine)","IN_PROGRESS",""]]]'
red_pass 700 "$(draft 523 '[["dco","COMPLETED","SUCCESS"]]' "\"ci_runs\":[$OLD_CI,$NEW_CI]")"
check "current CI is running and only the older run failed" events_are ""

fresh
world '[{"n":524,"auto":true,"contexts":'"$RED_ALL"'}]'
echo 'RERAN 524 (Majik.X.Flaky)' >"$FAKE_GH/refresh-524"
loop 1
check "the watcher asks pr-refresh to rerun the flaky job while the PR is out of draft" called 'refresh --rerun-flaky 524'
RETRY_CI='[1,null,1200,[["core-tests (engine)","COMPLETED","FAILURE",900,1000],["build-test","COMPLETED","FAILURE",850,900],["core-tests (engine)","QUEUED",""]]]'
red_pass 700 "$(draft 524 '[["dco","COMPLETED","SUCCESS"]]' "\"ci_runs\":[$RETRY_CI]")"
check "a draft with the rerun queued does not report the earlier failure" test "$(event_count 'RED ')" == 0
RETRY_CI='[1,"FAILURE",1200,[["core-tests (engine)","COMPLETED","FAILURE",900,1000],["build-test","COMPLETED","FAILURE",850,900],["core-tests (engine)","COMPLETED","FAILURE",-700,-600]]]'
red_pass 700 "$(draft 524 '[["dco","COMPLETED","SUCCESS"]]' "\"ci_runs\":[$RETRY_CI]")"
check "a re-failed job must wait for the aggregate check to catch up or ten minutes" test "$(event_count 'RED ')" == 0
red_pass 1300 "$(draft 524 '[["dco","COMPLETED","SUCCESS"]]' "\"ci_runs\":[$RETRY_CI]")"
check "only the current failure is reported at the deadline" events_are \
    "RED 524 core-tests (engine) (0000000); built by unknown"

fresh
world "[{\"n\":525,\"draft\":true,\"contexts\":$RED_ALL},{\"n\":526,\"draft\":true,\"contexts\":$RED_ALL},{\"n\":527,\"draft\":true,\"contexts\":$RED_SHARD}]"
loop 1
check "a new loop reports each completed red draft once from the batched read" events_are "RED 525 $JOBS|RED 526 $JOBS"
check "the first pass uses a single open-list call for all drafts" test "$(cat "$FAKE_GH/graphql-count")" == 1

# -- labels, holds, conflicts, approvals
fresh
red_pass 0 "$(draft 512 "$RED_ALL" '"labels":["needs-agent"]')"
red_pass 700 "$(draft 512 "$RED_ALL" '"labels":["needs-agent"]')"
check "needs-agent: an agent has it, no RED" test "$(event_count 'RED ')" == 0
red_pass 800 "$(draft 512 "$RED_ALL")"
check "the label gone and still red: said then" events_are "RED 512 $JOBS"
fresh
red_pass 0 "$(draft 513 "$RED_ALL" '"labels":["hold"]')"
check "a held draft is still its builder's: RED" events_are "RED 513 $JOBS"
fresh
red_pass 0 "$(drx 514 "$RED_ALL" '"labels":["hold"]')"
check "held and conflicted: the holder hears of the conflict, the session of the red" events_are \
    "RED 514 $JOBS|HELD 514 conflicts with main; the holder refreshes (head 0000000, notify its reviewer now)"
fresh0
spec=$(drx 515 "$RED_ALL")
red_pass 0 "$spec"
check "a conflicted draft that is red: RED, and the refresh is pending" events_are \
    "RED 515 $JOBS|REFRESH 515 draft conflicts with main, pending 0000000 on bbbbbbb"
red_pass 200 "$spec"
red_pass 300 "$spec"
check "the watcher still refreshes it" test "$(prepares) $(publishes)" == "1 1"
spec=$(draft 515 "$RED_ALL" '"sha":"'"$(printf 'c%.0s' {1..40})"'"')
red_pass 400 "$spec"
check "the head the watcher pushed is a new head: still red, said again" has \
    "RED 515 bot-server-gate (gate), build-test, core-tests (engine) (ccccccc); built by unknown"
check "once for each of the two heads" test "$(event_count 'RED 515 ')" == 2
fresh0
red_pass 0 "$(drx 516 "$RED_ALL" '"auto":true')"
check "a conflicted draft the watcher leaves alone is RED too" test "$(event_count 'RED 516 ')" == 1

fresh
red_pass 0 "$(draft 517 "$RED_ALL" '"comments":[["<!-- review:start --> Review.",900],["<!-- review:approved '"$(sha_of 517)"' -->",600]]')"
check "an approved draft that turns red: RED beside NOT-ENQUEUED" events_are \
    "RED 517 $JOBS|NOT-ENQUEUED 517 a draft is never enqueued (approved head 0000000)"

# -- out of draft: the same RED event unless the usual watch already handles it
fresh
red_pass 0 '[{"n":518,"contexts":'"$RED_ALL"'},{"n":519,"contexts":'"$RED_ALL"',"labels":["hold"]},
             {"n":520,"contexts":'"$RED_ALL"',"comments":[["<!-- review:start --> Review.",900]]},
             {"n":522,"contexts":'"$RED_ALL"',"labels":["needs-agent"]}]'
check "out of draft: free, held, and under review are RED on the first pass" events_are \
    "RED 518 $JOBS|RED 519 $JOBS|RED 520 $JOBS"
check "one open-list call and no writes for those failures" test "$(cat "$FAKE_GH/graphql-count")" == 1 -a ! -s "$FAKE_GH/calls"

fresh
red_pass 0 '[{"n":518,"contexts":'"$RED_SHARD"'}]'
red_pass 599 '[{"n":518,"contexts":'"$RED_SHARD"',"labels":["hold"]}]'
check "a running shard waits for ten minutes out of draft too" events_are ""
red_pass 600 '[{"n":518,"contexts":'"$RED_SHARD"',"labels":["hold"]}]'
check "a held red head is reported at ten minutes" events_are \
    "RED 518 core-tests (engine) (0000000); built by unknown"
red_pass 690 "$(draft 518 "$RED_SHARD")"
check "one RED for the same head across a hold and a return to draft" events_are \
    "RED 518 core-tests (engine) (0000000); built by unknown"

fresh
red_pass 700 '[{"n":520,"contexts":'"$RED_ALL"',"comments":[["<!-- review:start --> Review.",900],["<!-- review:approved '"$(sha_of 520)"' -->",600]]}]'
check "a red approved head is said once, by the reason it was not enqueued" events_are \
    "NOT-ENQUEUED 520 checks failed on the approved head: bot-server-gate (gate), build-test, core-tests (engine), security/snyk"
red_pass 790 '[{"n":520,"contexts":'"$RED_ALL"',"labels":["hold"],"labelled":[["hold",-5]],"comments":[["<!-- review:start --> Review.",900],["<!-- review:approved '"$(sha_of 520)"' -->",600]]}]'
check "a hold put on after that line does not say the failure again" test "$(event_count 'RED 520 ')" == 0

# -- "hold" pauses the watch's own triage, so a held pull request is said even when selected
for owner in '"auto":true' '"labels":["hold","shepherd"]' '"event":["REMOVED","FAILED_CHECKS",120]'; do
    fresh
    spec='{"n":518,"contexts":'"$RED_ALL,$owner"'}'
    [[ $owner == *hold* ]] || spec='{"n":518,"labels":["hold"],"contexts":'"$RED_ALL,$owner"'}'
    red_pass 700 "[$spec]"
    check "held and selected by the watch: RED ($owner)" test "$(event_count 'RED 518 ')" == 1
done
fresh0
world '[{"n":518,"labels":["hold"],"contexts":'"$RED_ALL"'}]'
now_is 1800000700
loop 2 --wake-on-merge 518
check "held and named with --wake-on-merge: one RED over two passes" test "$(event_count 'RED 518 ')" == 1
now_is 1800000000

for owner in '"auto":true' '"queue":true' '"labels":["shepherd"]' '"event":["REMOVED","FAILED_CHECKS",120]'; do
    fresh
    red_pass 700 '[{"n":518,"contexts":'"$RED_ALL,$owner"'}]'
    check "the active watch owns the failure ($owner)" test "$(event_count 'RED ')" == 0
done

# -- the 45-minute timer is still the fallback
fresh
red_pass 0 "$(draft 521 "$RED_ALL")"
red_pass 2760 "$(draft 521 "$RED_ALL")"
check "a red draft left alone after its RED still wakes as quiet" events_are \
    "RED 521 $JOBS|WAKE 521 red draft, no activity for 46 min"
now_is 1800000000

# ---- the timed Commander refresh ---------------------------------------------------------------

now_is 1800000000
# refreshed <seconds ago it last succeeded> <needs a person>
refreshed() {
    mkdir -p "$T/commander"
    printf 'succeeded %s\nperson %s\n' "$((NOW - $1))" "$2" >"$T/commander/health"
}
commander() { event_count COMMANDER-REFRESH; }

fresh
world '[]'
loop 2
check "no health file, no timed run here: nothing said" test "$(commander)" == 0
refreshed 86400 0
loop 1
check "a success a day ago is still in time" test "$(commander)" == 0

# look <minutes later>... — a loop looks at each of those times
look() {
    local after
    for after; do
        now_is $((1800000000 + after * 60))
        loop 1
    done
}
refreshed 86401 0
loop 3
check "an overdue run is not said at once: a PC that just woke has not run its timer" test "$(commander)" == 0
look 30 60 90
check "nor before two hours of looking" test "$(commander)" == 0
look 120
now_is 1800000000
check "no success for over a day is then said once" test "$(commander)" == 1
check "with when it last succeeded and no local path" events_are \
    "COMMANDER-REFRESH the timed run has not succeeded since $(stamp_at=$((NOW - 86401)); date -u -d "@$stamp_at" +%Y-%m-%dT%H:%M:%SZ): see refresh.log in its state folder"
loop 1
check "a restart does not say it again" test "$(commander)" == 1
refreshed 60 0
loop 2
check "a later success clears it, once" test "$(commander)" == 2
check "the cleared event" test "$(event_count 'COMMANDER-REFRESH cleared: the timed run succeeded')" == 1

fresh
world '[]'
refreshed 90000 0
look 0 30 60
look 1500 1530 1560 1590
check "a gap (the PC slept or was off) starts the two hours again" test "$(commander)" == 0
look 1620
check "and it is said after them" test "$(commander)" == 1
rm "$T/commander/health"
loop 1
check "a removed timer clears it without claiming a success" test "$(event_count 'COMMANDER-REFRESH cleared: no timed run')" == 1
now_is 1800000000

fresh
world '[]'
refreshed -7200 0
loop 1
refreshed 60 1
loop 2
check "a run that needs a person is said at once, once" test "$(event_count 'COMMANDER-REFRESH needs a person')" == 1
refreshed -7200 0
loop 1
check "a success in the future (the clock went back) changes nothing" test "$(commander)" == 1
refreshed 60 0
loop 1
check "and cleared" test "$(event_count 'COMMANDER-REFRESH cleared')" == 1

fresh
world '[]'
refreshed 90000 0
printf 'succeeded \n' >"$T/commander/health"
shep --once
check "a file read half written says nothing" lacks "COMMANDER-REFRESH"
printf 'succeeded 5\n' >"$T/commander/health"
shep --once
check "nor one without its second line" lacks "COMMANDER-REFRESH"
printf 'succeeded 09\nperson 0\n' >"$T/commander/health"
shep --once
check "nor a corrupt time" lacks "COMMANDER-REFRESH"
refreshed 90000 0
shep --once
check "--once prints it" has "COMMANDER-REFRESH the timed run has not succeeded"
check "and the pull requests are still read" last_is QUIET
loop 3 --dry-run
check "a dry loop prints it once" test "$(grep -c ' COMMANDER-REFRESH ' <<<"$OUT")" == 1

fresh
world '[]'
refreshed 60 0
echo 'failed 1' >>"$T/commander/health"
loop 2
check "a failed refresh is said at once, once" test "$(event_count 'COMMANDER-REFRESH the last refresh failed')" == 1
refreshed 30 0
loop 1
check "and cleared by the next success" test "$(event_count 'COMMANDER-REFRESH cleared')" == 1

# ---- the refresh started when main moves --------------------------------------------------------

cat >"$T/bin/commander" <<'EOF'
#!/usr/bin/env bash
dir=$FAKE_GH/..
echo "$*" >>"$dir/commander-calls"
while [[ -f $dir/commander-slow ]]; do
    ((SECONDS < 45)) || exit 1
    sleep 0.1
done
: >"$dir/commander-done"
EOF
chmod +x "$T/bin/commander"
MAIN_A=$(printf 'a%.0s' {1..40}) MAIN_B=$(printf 'b%.0s' {1..40})
# started <count> — waits a moment for the detached command, then compares
started() {
    local _
    for _ in {1..10}; do
        (($(cat "$T/commander-calls" 2>/dev/null | wc -l) < $1)) || break
        sleep 0.5
    done
    (($1 > 0)) || sleep 1
    (($(cat "$T/commander-calls" 2>/dev/null | wc -l) == $1))
}
reset_refresh() {
    if [[ -f $T/commander-slow ]]; then
        rm "$T/commander-slow"
        until_ok "the stand-in refresh finishes" test -f "$T/commander-done"
    fi
    fresh
    rm -rf "$T/commander-calls" "$T/commander-done" "$T/fixtures"
}

reset_refresh
world '[]' "$MAIN_A"
loop 2
check "no private fixtures on this machine: no refresh is started" started 0
mkdir "$T/fixtures"
shep --once
check "--once starts none" started 0
loop 2 --dry-run
check "nor does a dry run" started 0
loop 3
check "a loop starts one refresh for the head of main" started 1
check "after a merge, with the fixtures" grep -qxF -- "--after-merge --fixtures $T/fixtures" "$T/commander-calls"
loop 2
check "not again for the same head, also after a restart" started 1
world '[]' "$MAIN_B"
loop 2
check "one for the new head" started 2

reset_refresh
mkdir "$T/fixtures"
touch "$T/commander-slow"
world '[]' "$MAIN_A"
before=$SECONDS
loop 3
check "the loop does not wait for a refresh" test "$((SECONDS - before))" -lt 45
check "which was started" started 1
check "and the passes go on" test "$(cat "$FAKE_GH/graphql-count")" == 3

# The refresh outlives a loop that is killed outright, and must not keep its directory locked.
reset_refresh
mkdir "$T/fixtures"
touch "$T/commander-slow"
world '[]' "$MAIN_A"
echo "kill -9 \"\$PPID\"" >"$FAKE_GH/on-sleep/1"
loop 3
check "the loop was killed with a refresh running" started 1
rm "$FAKE_GH/on-sleep/1"
loop 2
check "and the next loop takes the directory" test "$CODE" == 130

reset_refresh
mkdir "$T/fixtures"
world '[]' "$MAIN_A"
SHEPHERD_COMMANDER=$T/bin/absent loop 3
check "a refresh that cannot start is one event" test "$(event_count 'COMMANDER-REFRESH could not start')" == 1
check "and the loop goes on" test "$(cat "$FAKE_GH/graphql-count")" == 3
rm -rf "$T/fixtures"

# ---- a drop on a slow runner alone (the queue run is judged, the head enqueued once more) ----

SLOW_T0=1800000000
HOSTED='The job has exceeded the maximum execution time of 12m0s'
PASSED_LOG='2026-12-23T09:00:00.0Z   ok    a suite line that passed'
CANCELED_LINE='2026-12-23T09:09:00.0Z ##[error]The operation was canceled.'
SLOW_ENQUEUED="ENQUEUED 340 approved head 0000000 is green: enqueued, hold removed"
# queue_run <log line> [annotation] [conclusion of the job] — the queue run 700 of pull
# request 340: one cut script leg (job 911) and the build-test that follows from it.
queue_run() {
    mkdir -p "$FAKE_GH/get"
    printf '%s\t%s\t%s\tcompleted\t%s\t.github/workflows/%s\n' \
        $((SLOW_T0 + 1000)) queue1 700 cancelled ci.yml \
        $((SLOW_T0 + 1000)) queue1 701 success dco.yml \
        $((SLOW_T0 + 500)) queue0 690 failure ci.yml >"$FAKE_GH/get/actions-runs"
    printf '911\tscript-suites (windows-slots-1)\t%s\tfalse\n912\tbuild-test\tfailure\ttrue\n' "${3-cancelled}" >"$FAKE_GH/get/700-jobs"
    printf '%s\n' "${2-$HOSTED}" >"$FAKE_GH/get/911-annotations"
    printf '%b\n' "$1" "${LOG_TAIL-$CANCELED_LINE}" >"$FAKE_GH/get/911-logs"
}
# enqueued_then_dropped [reason] — the watcher enqueues 340; 2000 s later the queue has removed it
enqueued_then_dropped() {
    fresh
    NOW=$SLOW_T0
    world "$(apr 340)"
    loop 1
    NOW=$((SLOW_T0 + 2000))
    world "$(apr 340 '"labels":[],"event":["REMOVED","'"${1-failed_checks}"'",600]')"
}
runs_read() { count_calls 'actions/runs?event=merge_group'; }

enqueued_then_dropped
queue_run "$PASSED_LOG"
loop 2
check "a drop on a time limit alone enqueues the same head once more" test "$(merged_calls)" == 2
check "naming the approved head" test "$(grep -c "^pr merge 340$MERGE_CALL $(sha_of 340)" "$FAKE_GH/calls")" == 2
check "with one event that says why" events_are "$SLOW_ENQUEUED|ENQUEUED 340 approved head 0000000 left the queue on a time limit alone (run 700; time limit, no test failed: script-suites (windows-slots-1)): enqueued again, once"
check "the run is read once" test "$(runs_read)" == 1
check "the cut job's annotation and log, not build-test's" uncalled "jobs/912"
check "no refresh beside it" uncalled "refresh "
# The second drop of that head, again a time limit, is only reported.
NOW=$((SLOW_T0 + 4000))
world "$(apr 340 '"labels":[],"event":["REMOVED","failed_checks",600]')"
loop 2
check "a second drop of the head is not enqueued" test "$(merged_calls)" == 2
check "and is reported" test "$(event_count 'NOT-ENQUEUED 340 .*enqueued it again once already')" == 1
check "without reading a run again" test "$(runs_read)" == 1

# A first drop that was not judged (a conflict) still counts: the next is the second.
enqueued_then_dropped merge_conflict
queue_run "$PASSED_LOG"
loop 1
NOW=$((SLOW_T0 + 4000))
world "$(apr 340 '"labels":[],"event":["REMOVED","failed_checks",600]')"
loop 1
check "after an earlier drop of the head, a time limit is not retried" test "$(merged_calls)" == 1
check "and no run is read for either" test "$(runs_read)" == 0

for reason in merge_conflict manual; do
    enqueued_then_dropped $reason
    queue_run "$PASSED_LOG"
    loop 2
    check "removed for $reason: not enqueued" test "$(merged_calls)" == 1
    check "removed for $reason: no run is read" test "$(runs_read)" == 0
    check "removed for $reason: reported once" test "$(event_count 'NOT-ENQUEUED 340 ')" == 1
done

# not_again <what> <text of the report> — the drop set up above is reported, never retried
not_again() {
    loop 2
    check "$1: not enqueued" test "$(merged_calls)" == 1
    check "$1: reported once" test "$(event_count 'NOT-ENQUEUED 340 left the queue after enqueue.*not enqueued again: ')" == 1
    check "$1: with the reason" grep -qF "$2" "$T/dir/events"
    check "$1: judged once" test "$(runs_read)" == 1
}
case_number=0
for failed in \
    '  Failed Engine.Tests.Activates [3 s]' \
    'Test Run Aborted.' \
    '  FAIL  both are recorded, the waiting one without a run' \
    'FAIL a check of a shell suite' \
    'not ok 3 - a node test' \
    'ci-job-summary: UNFINISHED-RUN The testhost stopped'; do
    enqueued_then_dropped
    queue_run "2026-12-23T09:00:00.0Z $failed"
    case_number=$((case_number + 1))
    not_again "failure line $case_number" 'a test failed before the time limit'
done
enqueued_then_dropped
queue_run "$PASSED_LOG"
rm "$FAKE_GH/get/911-logs"
not_again "an unreadable log" 'log not read'
enqueued_then_dropped
queue_run "$PASSED_LOG"
: >"$FAKE_GH/get/911-logs"
not_again "an empty log" 'log not read'
enqueued_then_dropped
LOG_TAIL='2026-12-23T09:05:00.0Z   ok    the last line that arrived' queue_run "$PASSED_LOG"
not_again "a log cut short" 'log not read'
enqueued_then_dropped
queue_run "$PASSED_LOG"
rm "$FAKE_GH/get/911-annotations"
not_again "unreadable annotations" 'not everything could be read'
enqueued_then_dropped
queue_run "$PASSED_LOG" 'The run was canceled by @someone.'
not_again "a job cancelled for another reason" '0 of 1 failed or cancelled jobs'
enqueued_then_dropped
queue_run "$PASSED_LOG" "$HOSTED" failure
not_again "a job that failed" 'a step failed in script-suites (windows-slots-1)'
enqueued_then_dropped
queue_run "$PASSED_LOG"
printf '911\tscript-suites (windows-slots-1)\tcancelled\tfalse\n913\tcore-tests (engine)\tfailure\ttrue\n' >"$FAKE_GH/get/700-jobs"
not_again "a failed job beside the cut one" 'a step failed in core-tests (engine)'
enqueued_then_dropped
queue_run "$PASSED_LOG"
printf '912\tbuild-test\tfailure\ttrue\n' >"$FAKE_GH/get/700-jobs"
not_again "only build-test failed" 'no job of run 700 ended at a time limit'
enqueued_then_dropped
queue_run "$PASSED_LOG"
sed -i 's/\t701\tcompleted\tsuccess/\t701\tcompleted\tfailure/' "$FAKE_GH/get/actions-runs"
not_again "another workflow of the queue entry failed" 'the queue run 701 of dco.yml ended failure'
enqueued_then_dropped
queue_run "$PASSED_LOG"
rm "$FAKE_GH/get/actions-runs"
not_again "the queue runs cannot be read" 'the queue runs could not be read'
enqueued_then_dropped
queue_run "$PASSED_LOG"
: >"$FAKE_GH/get/actions-runs"
not_again "no run of the entry" 'no CI run of its queue entry was found'

# The state file is lost, or holds half a line, after a drop: GitHub still shows
# the earlier removal, so the next one is not the first.
for state in lost torn; do
    fresh
    NOW=$((SLOW_T0 + 4000))
    queue_run "$PASSED_LOG"
    [[ $state == lost ]] || printf 'requeued:340:%s' "$(sha_of 340 | head -c 12)" >"$T/state"
    world "$(apr 340 '"labels":[],"removed_before":[2600],"event":["REMOVED","failed_checks",600]')"
    loop 2
    check "state $state after a second drop: not enqueued" no_merge
    check "state $state after a second drop: no run is read" uncalled "actions/runs"
    check "state $state after a second drop: reported" test "$(event_count 'NOT-ENQUEUED 340 ')" == 1
done
# A removal older than the head commit was another head's.
fresh
NOW=$((SLOW_T0 + 2000))
queue_run "$PASSED_LOG"
world "$(apr 340 '"labels":[],"removed_before":[250000],"event":["REMOVED","failed_checks",600]')"
loop 1
check "an earlier head's removal does not count" test "$(merged_calls)" == 1

# A guards leg at its own deadline is a time limit too.
enqueued_then_dropped
queue_run "$PASSED_LOG"
printf '911\tbot-server-gate (guards-core)\tfailure\ttrue\n' >"$FAKE_GH/get/700-jobs"
printf '%s\n' 'guards-core exceeded the build and test deadline. This is a timeout, not a test failure.' >"$FAKE_GH/get/911-annotations"
printf '%s\n' "$PASSED_LOG" '2026-12-23T09:09:00.0Z ##[error]guards-core exceeded the build and test deadline.' >"$FAKE_GH/get/911-logs"
loop 1
check "a guards leg at its deadline: enqueued again" test "$(merged_calls)" == 2

# Another head, a later hold or needs-agent: no run is read at all.
for spec in '"sha":"'"$(other_sha 1)"'","labels":[]' '"labels":["hold"],"labelled":[["hold",100]]' '"labels":["needs-agent"]' '"labels":[],"force":100'; do
    enqueued_then_dropped
    queue_run "$PASSED_LOG"
    world "$(apr 340 "$spec"',"event":["REMOVED","failed_checks",600]')"
    loop 1
    check "a drop with $spec: not enqueued" test "$(merged_calls)" == 1
    check "a drop with $spec: no run is read" test "$(runs_read)" == 0
done

# Mergeability that GitHub is still computing is a wait, then the drop is judged.
enqueued_then_dropped
queue_run "$PASSED_LOG"
world "$(apr 340 '"labels":[],"mergeable":"UNKNOWN","mss":"UNKNOWN","event":["REMOVED","failed_checks",600]')"
loop 1
check "mergeability unknown: nothing is said or read yet" test "$(event_count 'NOT-ENQUEUED ')$(runs_read)" == 00
world "$(apr 340 '"labels":[],"event":["REMOVED","failed_checks",600]')"
loop 1
check "and enqueued once it is known" test "$(merged_calls)" == 2

# A head queued by hand (no record of the watcher) is put back the same way.
fresh
NOW=$((SLOW_T0 + 2000))
queue_run "$PASSED_LOG"
world "$(apr 340 '"event":["REMOVED","failed_checks",600]')"
shep --once
check "approved, queued by hand and dropped on a time limit: enqueued once more" has "340 ENQUEUED approved head 0000000 left the queue; enqueued again: run 700"
check "through the queue, naming the head" called "pr merge 340$MERGE_CALL $(sha_of 340)"
check "and the hold the reviewer left is removed" called "DELETE repos/Majik-Gaming/majik/issues/340/labels/hold"

# The second enqueue fails: said once, not tried again.
enqueued_then_dropped
queue_run "$PASSED_LOG"
echo 'GraphQL: something went wrong' >"$FAKE_GH/merge-fail"
loop 3
check "a failed second enqueue is tried once" test "$(merged_calls)" == 2
check "and reported" test "$(event_count 'NOT-ENQUEUED 340 enqueuing 0000000 again after a time limit failed')" == 1

# A dry run reads and says, and writes nothing.
fresh
NOW=$((SLOW_T0 + 2000))
queue_run "$PASSED_LOG"
world "$(apr 340 '"event":["REMOVED","failed_checks",600]')"
shep --once --dry-run
check "a dry run says it would enqueue again, and why" has "would run gh pr merge 340 -R Majik-Gaming/majik --squash --auto --match-head-commit $(sha_of 340) and remove the label hold again: run 700"
check "a dry run merges nothing" no_merge
check "a dry run records nothing" test ! -e "$T/state"
NOW=1800000000

# ---- red scheduled runs on main ---------------------------------------------------

# workflow <file> <line of "on:">... — a workflow file
workflow() {
    local file=$SHEPHERD_WORKFLOWS/$1
    shift
    { echo 'name: w'; echo 'on:'; printf '%s\n' "$@"; echo 'jobs: {}'; } >"$file"
}
# runs <event> [<id> <workflow> <conclusion> <minute>]... — the listing of that event
runs() {
    local event=$1 list=''
    shift
    while (($#)); do
        list+="${list:+,}{\"id\":$1,\"path\":\".github/workflows/$2\",\"head_branch\":\"main\",\"event\":\"$event\",\"status\":\"completed\",\"conclusion\":\"$3\",\"created_at\":\"$(printf '2026-12-23T10:%02d:00Z' "$4")\",\"html_url\":\"https://github.com/Majik-Gaming/majik/actions/runs/$1\"}"
        shift 4
    done
    mkdir -p "$FAKE_GH/get"
    echo "{\"workflow_runs\":[$list]}" >"$FAKE_GH/get/runs-$event"
}
# run_log <id> <line>... — the log archive of a run: one job
run_log() {
    local id=$1
    shift
    printf '%s\n' "$@" | "$PY" -c 'import sys, zipfile
with zipfile.ZipFile(sys.argv[1], "w") as z:
    z.writestr("0_job.txt", sys.stdin.read())
    z.writestr("job/1_step.txt", "")' "$FAKE_GH/get/$id-logs"
}
# due [<passes>] — a loop started again a quarter of an hour later
due() { NOW=$((NOW + 900)); loop "${1:-1}"; }
reads() { count_calls "GET repos/Majik-Gaming/majik/actions/"; }
url() { echo "https://github.com/Majik-Gaming/majik/actions/runs/$1"; }
scheduled_world() {
    fresh
    rm -rf "$SHEPHERD_WORKFLOWS"
    mkdir -p "$SHEPHERD_WORKFLOWS"
    workflow nightly.yml '  schedule:' "    - cron: '1 2 * * *'" '  workflow_dispatch:'
    workflow weekly.yml '  workflow_dispatch:' '  # a comment' '  schedule:' "    - cron: '1 2 * * 0'"
    workflow push.yml '  push:' '    paths: [schedule.txt]'
    world '[]'
    NOW=1800000000
}

# Every workflow of this repository with a cron line is one the watcher covers.
all_covered() {
    "$PY" -I -c 'import importlib.util as u, pathlib, sys
spec = u.spec_from_file_location("s", sys.argv[1]); m = u.module_from_spec(spec); spec.loader.exec_module(m)
crons = {p.name for p in pathlib.Path(sys.argv[2]).glob("*.y*ml") if "- cron:" in p.read_text(encoding="utf-8")}
sys.exit(0 if crons and m.scheduled_workflows(sys.argv[2]) == crons else 1)' "$here/pr-shepherd-scheduled.py" "$repo/.github/workflows"
}
check "every workflow of the repository with a cron line is covered" all_covered

# Red once, still red, then recovered by a run started by hand.
scheduled_world
runs schedule 11 nightly.yml failure 1 12 push.yml failure 1
runs workflow_dispatch
run_log 11 'building' '##[error]Process completed with exit code 1.'
loop 3
check "one read in a quarter of an hour, however many passes" test "$(reads)" == 1
check "and nothing is said before the runs started by hand are read" events_are ''
due
check "the runs started by hand are read next" called 'event=workflow_dispatch&status=completed'
due
check "then the log of the run, and the red is said" events_are "SCHEDULED-RED nightly.yml $(url 11)"
check "one read each time" test "$(reads)" == 3
runs schedule 13 nightly.yml failure 2 11 nightly.yml failure 1
due
due
due
check "still red, also after restarts and a newer red run: not said again" events_are "SCHEDULED-RED nightly.yml $(url 11)"
runs workflow_dispatch 14 nightly.yml success 3
due
due
check "a run started by hand that passed is a recovery" events_are "SCHEDULED-RED nightly.yml $(url 11)|SCHEDULED-OK nightly.yml $(url 14)"
due
due
check "said once" test "$(event_count SCHEDULED)" == 2
runs schedule 15 nightly.yml failure 4
run_log 15 '##[error]Process completed with exit code 1.'
due
due
due
check "a newer scheduled failure is a new red" test "$(event_count "SCHEDULED-RED nightly.yml $(url 15)")" == 1
runs schedule 16 nightly.yml success 5
due
due
check "and a newer scheduled success recovers it" test "$(event_count "SCHEDULED-OK nightly.yml $(url 16)")" == 1

# A workflow that asks for every red run to be said.
scheduled_world
workflow nightly.yml '  schedule:' "    - cron: '1 2 * * *'"
sed -i '1i # pr-shepherd: say every red run' "$SHEPHERD_WORKFLOWS/nightly.yml"
runs schedule 61 nightly.yml failure 1
runs workflow_dispatch
run_log 61 '##[error]Process completed with exit code 1.'
loop 1
due
due
check "its first red is said" events_are "SCHEDULED-RED nightly.yml $(url 61)"
due
due
due
check "and once, while no newer run ends" events_are "SCHEDULED-RED nightly.yml $(url 61)"
runs schedule 62 nightly.yml failure 2 61 nightly.yml failure 1
run_log 62 '##[error]Process completed with exit code 1.'
due
due
due
due
check "a newer red run is said too" events_are "SCHEDULED-RED nightly.yml $(url 61)|SCHEDULED-RED nightly.yml $(url 62)"

# Already made good by hand before the watcher first saw it: nothing to say.
scheduled_world
runs schedule 21 weekly.yml failure 1 20 nightly.yml cancelled 2
runs workflow_dispatch 22 weekly.yml success 3
loop 1
due
due
check "an old red run that was run again by hand is not said" events_are ''
check "and its log is not read" uncalled '/logs'

# A scheduled workflow with no run yet, and a cancelled run, are not red.
scheduled_world
runs schedule 31 nightly.yml cancelled 1
loop 1
due
check "no run yet and a cancelled run are not red" test "$(event_count SCHEDULED)$(count_calls 'event=workflow_dispatch')" == 00

# GitHub could not be read: said as such, and said again only if it then fails for real.
scheduled_world
runs schedule 41 nightly.yml failure 1
runs workflow_dispatch
run_log 41 'gh: HTTP 502: Bad Gateway (https://api.github.com/x)' '##[error]Process completed with exit code 1.'
loop 1
due
due
check "a failure to read GitHub is named" events_are "SCHEDULED-RED nightly.yml $(url 41) (GitHub could not be read: re-run it, no item)"
runs schedule 42 nightly.yml failure 2
run_log 42 "  UNREADABLE signature x (#1): could not read the item's state from GitHub (502); re-run the job" 'STALE (a listed one) means' '##[error]Process completed with exit code 1.'
due
due
due
check "the gate's unreadable entries alone are the same" test "$(event_count SCHEDULED)" == 1
runs schedule 43 nightly.yml failure 3
run_log 43 "UNREADABLE signature x (#1): could not read the item's state from GitHub (502)" 'NEW signature y' '##[error]Process completed with exit code 1.'
due
due
due
check "then a real failure is said" test "$(event_count "SCHEDULED-RED nightly.yml $(url 43)")" == 1
check "without the note" lacks "$(url 43) ("

# A log that cannot be read does not hold the red back.
scheduled_world
runs schedule 51 nightly.yml failure 1
runs workflow_dispatch
loop 1
due
due
check "a red whose log cannot be read is said" events_are "SCHEDULED-RED nightly.yml $(url 51) (log not read)"

# GitHub refuses: the loop pauses, then goes on where it was.
scheduled_world
runs schedule 61 nightly.yml failure 1
echo 'HTTP 429: secondary rate limit' >"$FAKE_GH/get/runs-schedule.err"
loop 2
check "a refused read pauses the watcher" test "$(event_count PAUSED) $(event_count SCHEDULED)" == "1 0"
check "and is not made again within a quarter of an hour" test "$(reads)" == 1
rm "$FAKE_GH/get/runs-schedule.err"
runs workflow_dispatch
run_log 61 '##[error]Process completed with exit code 1.'
due
due
due
check "after it the red is said" test "$(event_count "SCHEDULED-RED nightly.yml")" == 1

# A used-up hourly quota of the REST API stops only these reads: merges (GraphQL) go on.
scheduled_world
printf 'HTTP/2.0 403 Forbidden\r\nDate: %s\r\nX-Ratelimit-Remaining: 0\r\nX-Ratelimit-Reset: %s\r\nX-Ratelimit-Resource: core\r\n\r\n{"message":"API rate limit exceeded"}\n' \
    "$(date -u -d "@$NOW" '+%a, %d %b %Y %H:%M:%S GMT')" "$((NOW + 3000))" >"$T/refusal"
runs schedule 66 nightly.yml failure 1
cp "$T/refusal" "$FAKE_GH/get/runs-schedule"
echo 'gh: API rate limit exceeded (HTTP 403)' >"$FAKE_GH/get/runs-schedule.err"
loop 2
check "a used-up REST quota does not pause the watcher" test "$(event_count PAUSED) $(paste -sd' ' "$FAKE_GH/sleeps")" == "0 90 90"

# An archive that is not one does not hold the red back.
scheduled_world
runs schedule 52 nightly.yml failure 1
runs workflow_dispatch
echo 'not a zip' >"$FAKE_GH/get/52-logs"
loop 1
due
due
check "a red whose log is no archive is said" events_are "SCHEDULED-RED nightly.yml $(url 52) (log not read)"

# A workflow removed or renamed while red is dropped from the record.
scheduled_world
runs schedule 53 nightly.yml failure 1
runs workflow_dispatch
run_log 53 '##[error]Process completed with exit code 1.'
loop 1
due
due
rm "$SHEPHERD_WORKFLOWS/nightly.yml"
due
due
check "a removed workflow says nothing more and keeps the loop quiet" test "$(event_count SCHEDULED) $(event_count ERROR)" == "1 0"

# Reads that keep failing are reported.
scheduled_world
loop 1
due
due
check "three reads that fail are an ERROR" test "$(event_count 'ERROR could not read the scheduled runs')" == 1

# --once and a dry loop read nothing.
scheduled_world
runs schedule 71 nightly.yml failure 1
shep --once
loop 1 --dry-run
check "--once and a dry run read no scheduled runs" uncalled "/actions/"

# ---- a report that runs after CI (355796449) --------------------------------------

# after_runs <workflow> [<id> <conclusion> <minute>]... — its runs, started after CI
after_runs() {
    local name=$1 args=()
    shift
    while (($#)); do
        args+=("$1" "$name" "$2" "$3")
        shift 3
    done
    runs workflow_run "${args[@]}"
    mv "$FAKE_GH/get/runs-workflow_run" "$FAKE_GH/get/$name-runs"
}
after_reads() { count_calls 'actions/workflows/slow.yml/runs?branch=main'; }
slow_red() { echo "SCHEDULED-RED slow.yml $(url "$1")"; }
slow_world() {
    scheduled_world
    rm "$SHEPHERD_WORKFLOWS"/*
    workflow slow.yml '  workflow_run:' '  schedule:' "    - cron: '41 8 * * *'"
    sed -i '1i # pr-shepherd: say its runs after CI' "$SHEPHERD_WORKFLOWS/slow.yml"
    runs schedule
    runs workflow_dispatch
}

check "the slow-leg report asks for its runs after CI" grep -qx '# pr-shepherd: say its runs after CI' "$repo/.github/workflows/ci-slow-legs.yml"

slow_world
after_runs slow.yml 91 success 1 92 failure 2
run_log 92 'Legs over 70% of their limit: core-tests (engine).' '##[error]Process completed with exit code 1.'
loop 1
check "the runs after CI are read" test "$(after_reads)" == 1
loop 3
due
check "not again within half an hour" test "$(after_reads)" == 1
due 1
due
due
check "a red one is said" events_are "$(slow_red 92)"
after_runs slow.yml 93 failure 3 92 failure 2
run_log 93 '##[error]Process completed with exit code 1.'
due
due
due
check "once, while it stays red" events_are "$(slow_red 92)"
after_runs slow.yml 94 success 4 93 failure 3
due
due
due
check "and its recovery once" events_are "$(slow_red 92)|SCHEDULED-OK slow.yml $(url 94)"

# Cancelled and skipped runs say nothing, and a newer green run hides an older scheduled red.
slow_world
runs schedule 95 slow.yml failure 1
after_runs slow.yml 96 success 2 97 skipped 3 98 cancelled 4
loop 1
due
due
due
check "a red scheduled run that a later run made good is not said" events_are ''

# A workflow without the line is read by its schedule alone.
scheduled_world
loop 1
due
check "other workflows cost no extra read" uncalled "actions/workflows/"

# ---- red scheduled runs of the client (355441787) ---------------------------------

# client_runs <event> [<id> <workflow> <conclusion> <minute>]... — runs, of the client
client_runs() {
    runs "$@"
    sed 's|Majik-Gaming/majik/|Majik-Gaming/majik.client/|g' "$FAKE_GH/get/runs-$1" >"$FAKE_GH/get/client-runs-$1"
    rm "$FAKE_GH/get/runs-$1"
}
client_url() { echo "https://github.com/Majik-Gaming/majik.client/actions/runs/$1"; }
client_red() { echo "SCHEDULED-RED Majik-Gaming/majik.client $1 $(client_url "$2")"; }
client_reads() { count_calls "GET repos/Majik-Gaming/majik.client/actions/"; }
# client_due [<reads>] — so many times half an hour later, one read each
client_due() { local n; for ((n = 0; n < ${1:-1}; n++)); do NOW=$((NOW + 1800)); loop 1; done; }
export SHEPHERD_CLIENT_REPO=Majik-Gaming/majik.client
scheduled_world
rm "$SHEPHERD_WORKFLOWS"/* # the engine has none here
client_runs schedule 81 ui-scenarios.yml failure 1 82 preview-sweep.yml success 1
client_runs workflow_dispatch
run_log 81 '##[error]Process completed with exit code 1.'
loop 2
due
check "the client is read once in half an hour" test "$(client_reads)" == 1
NOW=$((NOW + 900))
loop 1
client_due
check "a red run of the client is said, with its repository" events_are "$(client_red ui-scenarios.yml 81)"
client_due 2
check "once" events_are "$(client_red ui-scenarios.yml 81)"
client_runs schedule 83 ui-scenarios.yml failure 2 81 ui-scenarios.yml failure 1
run_log 83 '##[error]Process completed with exit code 1.'
client_due 4
check "a newer red run of one that stays red is not" events_are "$(client_red ui-scenarios.yml 81)"
client_runs schedule 84 ui-scenarios.yml cancelled 3 83 ui-scenarios.yml failure 2
client_due 2
check "a cancelled run says nothing either way" events_are "$(client_red ui-scenarios.yml 81)"
client_runs schedule 85 ui-scenarios.yml success 4
client_due 2
check "its recovery once" test "$(event_count "SCHEDULED-OK Majik-Gaming/majik.client ui-scenarios.yml $(client_url 85)") $(event_count SCHEDULED)" == "1 2"
client_runs schedule 86 ui-scenarios.yml failure 5
run_log 86 '##[error]Process completed with exit code 1.'
client_due 4
check "and a red after it is said again" test "$(event_count "$(client_red ui-scenarios.yml 86)") $(event_count SCHEDULED)" == "1 3"
rm "$FAKE_GH"/get/client-runs-*
client_due
client_due
client_due
check "reads that fail are an ERROR that names the client, and nothing new about the runs" \
    test "$(event_count 'ERROR could not read the scheduled runs of Majik-Gaming/majik.client') $(event_count SCHEDULED)" == "1 3"
export SHEPHERD_CLIENT_REPO=
rm -rf "$SHEPHERD_WORKFLOWS"
NOW=1800000000

# ---- a check that hangs (356702757) -----------------------------------------------

# A real start time and a distinct job id per attempt, with a skipped job among the finished ones.
DONE='["core-tests (engine)","COMPLETED","SUCCESS"],["api-tests (rest)","COMPLETED","SUCCESS"],["build-test","COMPLETED","SUCCESS"],["auto-merge","COMPLETED","SKIPPED",0,3600]'
running() { echo '["'"$1"'","IN_PROGRESS","",0,'"$2"',"'"$3"'"]'; }
hung_world() { world '[{"n":130,"draft":true,"contexts":['"$DONE,$1"']}]'; }

fresh
hung_world "$(running dco 360 901)"
loop 2
check "a small check far past its usual time, the rest finished: said once" \
    events_are "HUNG 130 dco running 6 min (0000000)"
check "one query per pass, nothing else read or written" \
    test "$(cat "$FAKE_GH/graphql-count") $(lookups)$(cat "$FAKE_GH/calls" 2>/dev/null)" == "2 0"
loop 1
check "not again after a restart" test "$(event_count HUNG)" == 1
# The older attempt must be unseen or its saved HUNG key would mask a stale alert.
hung_world "$(running dco 600 900),$(running dco 30 902)"
loop 1
check "a fresh rerun supersedes the old delayed check" test "$(event_count HUNG)" == 1
hung_world "$(running dco 360 902)"
loop 2
check "a rerun of the same head can hang too" test "$(event_count HUNG)" == 2
hung_world "$(running 'bot-server-gate (bot)' 660 916)"
loop 1
check "a shorter matrix job has its own limit" test "$(event_count 'HUNG 130 bot-server-gate (bot) running 11 min')" == 1

fresh
world '[
  {"n":131,"draft":true,"contexts":['"$DONE,$(running dco 299 903)"']},
  {"n":132,"draft":true,"contexts":['"$DONE,$(running 'bot-server-gate (guards-core-engine)' 1199 904)"']},
  {"n":133,"draft":true,"contexts":['"$DONE"',["dco","QUEUED","",0,3600]]},
  {"n":134,"draft":true,"contexts":['"$DONE"',["dco","COMPLETED","CANCELLED",0,3600]]},
  {"n":135,"draft":true,"more_checks":true,"contexts":['"$DONE,$(running dco 3600 905)"']},
  {"n":136,"queue":true,"contexts":['"$DONE,$(running dco 3600 906)"']},
  {"n":137,"draft":true,"ci_runs":[[1,"",3600,['"$(running dco 3600 907)"'],"DCO","/actions/workflows/dco.yml","merge_group"]]},
  {"n":138,"draft":true,"contexts":['"$DONE,$(running dco 3600 908),$(running 'core-tests (costs)' 90 909),$(running 'full-game-gate' 90 910),$(running 'client-contract' 90 911)"']}
]'
loop 1
check "no hang within budget, for queued or finished jobs, partial lists, the queue or many unfinished jobs" \
    events_are ""

fresh
world '[{"n":139,"labels":["hold"],"contexts":['"$DONE,$(running dco 600 912),$(running 'bot-server-gate (guards-core-engine)' 1260 913),$(running 'client-contract' 60 914)"']}]'
loop 2
check "of three remaining checks on a held head, only the two overdue ones are said, each once" \
    test "$(event_count HUNG)" == 2
check "the short job is named" test "$(event_count 'HUNG 139 dco running 10 min')" == 1
check "the long suite gets its full time" test "$(event_count 'HUNG 139 bot-server-gate (guards-core-engine) running 21 min')" == 1

fresh
hung_world "$(running dco 3600 915)"
shep --once
check "a single pass says it and wakes" has "130 HUNG dco running 60 min"
check "a single pass ends with WAKE" has "WAKE 130"

watcher_gaps
if ((failures)); then
    echo "pr-shepherd: $failures check(s) failed"
    exit 1
fi
echo "pr-shepherd: every check passed"
