#!/usr/bin/env bash
# Watches the open pull requests so that no session has to (#5369). One GraphQL
# query per page reads the open pull requests; the script then labels the ones that
# need an agent, hands the ones that only need bringing up to date to
# tools/pr-refresh.sh, and says nothing else. Git Bash; needs gh and python (and
# whatever pr-refresh.sh needs, for the refreshes).
#
#   tools/pr-shepherd.sh [--once] [--wake-on-merge PR[,PR...]] [--quiet-after MINUTES] [--dry-run] [--dir DIR]
#                        [--repo OWNER/NAME] [PR...]
#   tools/pr-shepherd.sh --loop|--restart [--interval SECONDS] [--wake-on-merge PR[,PR...]]
#                        [--quiet-after MINUTES] [--dry-run] [--dir DIR] [--repo OWNER/NAME] [PR...]
#   tools/pr-shepherd.sh --stop [--dir DIR] [--repo OWNER/NAME]
#   --once        one pass, then exit (the default)
#   --loop        a pass every --interval seconds (90 or more; 90 is the default)
#                 until it is stopped. A wake does not end it: it is a line
#                 appended to DIR/events (#5975)
#   --restart     --loop, after stopping the loop that already runs on DIR
#   --stop        ask the loop on DIR to stop and wait until it has. It finishes
#                 the refresh it is running first
#   --dir DIR     where it keeps its files (below); SHEPHERD_DIR also sets it.
#                 The default is $TMPDIR/pr-shepherd-<repo>
#   --wake-on-merge PR[,PR...]
#                 report when one of these pull requests is merged or closed.
#                 May be repeated. They are watched like positional ones, but do
#                 not limit the pass, and a queue drop, a conflict or a flaky
#                 failure on one is refreshed as on any other unless it is held.
#                 A loop also takes them from DIR/wake-on-merge, read every pass.
#                 This is how a session waits for a merge: it writes no watcher.
#   --quiet-after MINUTES
#                 wake for a "needs-agent" or "hold" pull request with no new commit
#                 and no new comment for this long (45 is the default)
#   --dry-run     decides and prints; writes nothing to GitHub, runs no refresh
#   --repo        the repository read (default Majik-Gaming/majik). Refreshes
#                 always act on the repository pr-refresh.sh is checked out in.
#   PR...         limit the pass to these pull requests (drafts included)
#
# A draft is its builder's (majik.project#203): never refreshed, red or not, and
# commented on only by the one comment that records its "hold-auto" (below). A green one (every check on the head concluded as success, neutral or
# skipped, build-test and dco among them, no conflict) is reported as READY, once
# for each head commit, unless it has the label "needs-agent"; "hold" does not hide
# a draft. When only client-contract is red the session is woken to read its log.
# Every open draft is read; none has to be named. The shepherd never marks one
# ready.
#
# Reviewers (majik.project#204). The shepherd puts its own label "hold-auto" on a pull
# request the first time it sees it, once: a draft, or one that nobody has queued or
# asked to merge (no auto-merge, no queue event, no label "hold", "shepherd" or
# "needs-agent", no review started). "hold" is a person's or an agent's and the
# shepherd never adds or removes it; "hold-auto" is the shepherd's and nobody else
# should use it. Both pause refreshes and triage. Ownership is on GitHub, not only in
# the state file: before the label the shepherd writes a comment that begins with
# "<!-- pr-shepherd:hold-auto -->". That comment records the decision (a label
# somebody removed is not put back, state file or none) and proves the label is the
# shepherd's. It takes "hold-auto" off when a pull request out of draft is asked to
# merge (auto-merge, or the queue), whoever did that may not know of the label, but
# only when it has the comment or its own record of the label; else it leaves the
# label and says so (ERROR). A comment history longer than the poll reads, with no
# marker in it, is unknown: nothing is labelled. Removing a label is by name, so it
# is never done to "hold": that is how a reviewer's replacement of it stays safe.
# An open pull request that is not a draft, is green and has had no READY for its head
# and no review is reported READY too. A manual hold may already have a reviewer, so
# it does not trigger READY. The reviewer posts a comment beginning with
# "<!-- review:start -->". READY also names the route,
# "route architect (...)" when a changed file matches tools/review-routes.txt and "route
# reviewer" when all changed paths are known and none does, and the builder's
# provider (the body line "Built by:",
# else the commits' Co-Authored-By trailers), so that the session starts the other
# provider's reviewer. The open-list query includes the inputs for READY.
#
# A pull request is watched when it is open, not a draft, and has auto-merge on,
# a merge queue entry or the label "shepherd" (put the label on a pull request
# that has auto-merge off but should be watched), or the queue dropped it in the
# last 6 hours (a drop clears auto-merge). The label "needs-agent" takes a pull
# request out of the watch: an agent has it; remove the label when it is done.
# "hold" leaves refreshes and triage to the holder, even on a named pull request
# (on a draft, which is never refreshed, it changes nothing).
#
# An agent may stop without a word (#5851), so either label is timed for every open
# pull request but a draft and one the merge queue can still merge, whether or not
# it is watched otherwise. So is a red or conflicted draft without "needs-agent"
# ("red draft"): its builder may have stopped. The time runs from the first pass that saw the label
# on the head commit, or from the last
# comment written or edited since. When it reaches --quiet-after the pass prints
# "<number> NEEDS-AGENT <label>, no activity for <m> min" and wakes, once for
# each head commit. Only commits and comments count: an agent that is running tests
# looks quiet, so the wake asks for a check, not for a replacement.
#
# Pull request lines on stdout: <number> <STATE> <detail>, except HELD below.
#   MERGING     in the merge queue (read from the queue entry: GitHub clears the
#               auto-merge flag when it queues a pull request)
#   WAITING     checks running, or within the grace period of a push (90 s), or
#               left the queue less than a minute ago
#   OK          every check is green and nothing is wanted of it
#   RED         a required check failed (CI job or dco). A pull request with a
#               failed check keeps auto-merge on and never queues. Runs
#               pr-refresh.sh --rerun-flaky once (re-runs a known flaky failure,
#               rebuilds drifted tables, merges main); what it cannot fix gets
#               the label and ONE comment naming the failed checks, once for each
#               head commit
#   CONFLICT    conflicts with main, so GitHub starts no CI run: pr-refresh.sh
#   HELD <number> conflicts with main; the holder refreshes (once per head)
#   DROPPED     the merge queue removed it (failed, conflict, timeout): pr-refresh.sh
#   STUCK       green with auto-merge on, no queue entry 20 minutes after the push:
#               pr-refresh.sh (brings it up to date, sets auto-merge again); still
#               not queued after 3 tries: label and comment
#   IDLE        green, label "shepherd", auto-merge off 30 minutes after the push:
#               label and one comment (it never sets auto-merge itself)
#   NO-CI       10 minutes after the head commit (or the last update of the pull
#               request, if later) no CI job
#               or no dco check exists for it, or CI finished and build-test never
#               reported: label and a comment "CI never started for <sha>"
#   UNQUEUED    green, auto-merge off, no queue entry, no label shepherd 20 minutes
#               after the push (#173): label and one comment. It never sets
#               auto-merge itself. The label "hold" opts a pull request out.
#   UNMERGEABLE a merge queue entry in state UNMERGEABLE, seen for 3 minutes:
#               pr-refresh.sh (#5831), which trial-merges main: conflicts in
#               generated tables only are rebuilt (dequeued, pushed, auto-merge
#               set again); any other conflict gets the label, naming the files;
#               so does an entry that merges cleanly with main. While entries are
#               ahead of it and it does not conflict with main, it waits for them
#               (an hour at most). One that left the queue during that refresh and
#               was not queued again (the refresh was stopped half way) gets the
#               label
#   REFRESHED   pr-refresh.sh pushed, re-ran or re-enqueued it
#   NEEDS-AGENT labelled "needs-agent" (now, or earlier; or its agent went quiet)
#   READY       a draft went green: mark it ready and start its reviewer; or a
#               green pull request out of draft has no reviewer: start one
#   DRAFT-RED   a draft is green but for client-contract
#   GONE        a PR named on the command line that is not open; with
#               --wake-on-merge, a number GitHub does not know (not found)
#   MERGED      a --wake-on-merge pull request was merged
#   CLOSED      a --wake-on-merge pull request was closed without a merge
#
# --once prints "WAKE <numbers>" when this pass added the label needs-agent to
# at least one pull request, or found one gone quiet, else "QUIET", and exits 0.
# A number woken for a quiet agent is followed by the reason:
# "WAKE 12 (needs-agent, no activity for 46 min) 15". When a --wake-on-merge pull
# request was merged or closed it prints "DONE merged=<numbers|->
# closed=<numbers|->" (numbers separated by commas) before that. It exits 3 on an
# error it cannot get past (a query that keeps failing, a rate limit).
#
# The loop and its events (#5975). One writer per repository and state directory. Each event is
# one line, "<UTC time> <KIND> ...", appended to DIR/events as it happens (and
# printed). At 1 MiB events rotates to events.1:
#   WAKE <number> <reason>   labelled needs-agent now, its agent went quiet, or
#                            a draft is green but for client-contract
#   READY <number> <detail>  green and waiting for a reviewer; the detail names the
#                            route and the builder's provider
#   MERGED <number>          a tracked pull request was merged ...
#   CLOSED <number>          ... or closed; said once
#   HELD <number> ...        a held pull request conflicts with main; once per head
#   GONE <number> ...        a --wake-on-merge number GitHub does not know
#   ERROR <what>             GitHub cannot be read, or a bad line in the list;
#                            a rate limit ends the loop with exit 3
#   OK <what>                it can be read again
#   DISK <what>              free space is still low after the prune check
#   STOPPED (exit <n>)       the loop ended
# A session starts `tools/pr-shepherd.sh --loop` in the background once and
# follows the file (`tail -n 0 -F DIR/events`). Agents never poll GitHub.
#
# Tracked pull requests: DIR/wake-on-merge (numbers, separated by spaces, commas
# or lines; "# " starts a comment) and --wake-on-merge, which are also watched as
# above; and every pull request a pass has seen labelled "hold" or "hold-auto",
# which is only reported when it is merged or closed (it stays tracked after the
# label goes).
# Edit the file at any time; no restart is needed.
#
# Stopping: --stop, --restart, SIGTERM and SIGINT wait for the running
# pr-refresh.sh (and prune), act on its answer and then end the loop (exit 130). A loop that
# was killed outright leaves a marker: the next one waits for that refresh if it
# still runs, and otherwise runs it again at once, the lost try not counted.
# Exit 2 on a bad command line, 3 on a rate limit or missing tool, 4 when a\n# writer already runs on DIR.
#
# Disk space: each pass first checks the umbrella's volume. Below 30 GiB it runs
# tools/prune-worktrees.mjs --apply from the umbrella, except in --dry-run. A
# prune takes minutes and reads GitHub, so it runs at most once an hour, never two
# at once, and a stop waits for it. Still below 10 GiB it reports DISK (an event
# of a loop, a line of --once), at most once an hour while space stays low and at
# once on a new fall; the pass goes on. Set SHEPHERD_UMBRELLA for a separate
# engine worktree. For a test, SHEPHERD_PRUNE_GIB and SHEPHERD_WAKE_GIB override
# the thresholds.
#
# The GraphQL secondary rate limit is shared by every agent on the account: one
# open-list query per page (and one separate batch for tracked PRs outside
# that answer), never faster than
# every 90 seconds. On a rate limit the shepherd stops without retrying.
# A rejected refresh push is rechecked on the next pass before escalation. A pull
# request the refresh had taken out of the merge queue is labelled on that pass if
# it conflicts, else when it is still not queued 20 minutes after the last push.
# Labels and comments go through the REST API, one write a second at most.
#
# Files in DIR: events, wake-on-merge, state, pid (the running loop), refreshing/
# (the marker of a running refresh), pruning (of a running prune) and logs/.
#
# It never merges, closes, force-pushes or enqueues a pull request that had no
# auto-merge; only pr-refresh.sh pushes, enqueues or dequeues, by its own rules. It records
# what it did in DIR/state: a pull request is reported once
# for each head commit, and a comment carries a hidden marker
# <!-- pr-shepherd:<kind>:<head sha> --> that is looked for in the comments read.
# The quiet timer is in the same file: needs:<pr>:<sha> is when either agent label
# was first seen, cleared:<pr>:<sha> that both were seen gone, quiet:<pr>:<sha> that
# the wake was given. The wake and held conflict records survive restarts. track:<pr>
# (seen held), over:<pr> (reported merged or closed), open:<pr> (seen open
# again), ready:<pr>:<sha> and contract:<pr>:<sha> (reported), first:<pr> (seen
# once, so never labelled "hold-auto" again), holding:<pr> (the shepherd put the
# label on) and reviewed:<pr> (a review started) are kept for good; a lost state
# file loses none of what matters, the comments on GitHub say it again; resume:<kind>:<pr>:<sha> takes back a try.
# Tests: tools/pr-shepherd.tests.sh (SHEPHERD_NOW, SHEPHERD_STATE, SHEPHERD_REFRESH,
# SHEPHERD_SLEEP and SHEPHERD_ROUTES stand in for the clock, the state file,
# pr-refresh.sh, sleep and the routes).
set -uo pipefail

SCRIPT_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)

DEFAULT_REPO=Majik-Gaming/majik
MIN_INTERVAL=90      # seconds between two passes, and so between two queries
GRACE=90             # after a push: auto-merge may not be registered, CI not started
NOCI_AFTER=600       # no CI run this long after the head commit: it never started
BT_AFTER=300         # CI jobs done and build-test absent this long: it never started
STUCK_AFTER=1200     # green with auto-merge on, and still no queue entry this long after the push
IDLE_AFTER=1800      # green, labelled "shepherd", auto-merge off this long after the push
UNQUEUED_AFTER=1200  # green, auto-merge off, no label, not queued this long after the push: reported
UNMERGEABLE_AFTER=180  # a queue entry in state UNMERGEABLE this long (seen on two passes): acted on
AHEAD_MAX=3600         # how long an UNMERGEABLE entry that conflicts only with entries ahead waits for them
DROP_GRACE=60        # the queue entry clears a little before the state flips to MERGED
DROP_MAX_AGE=21600   # a drop older than this was dealt with or left alone on purpose
RETRY_AFTER=300      # between two tries of pr-refresh.sh on the same pull request and commit
MAX_TRIES=3
KEEP_STATE=259200
DISK_EVERY=3600      # a prune, and a DISK wake, at most this often
KEEP_QUIET=2592000   # first-seen and cleared timestamps for quiet timers
EVENT_BYTES=1048576  # rotate at 1 MiB and keep one previous file
QUIET_AFTER=45       # minutes without a commit or comment before an agent's pull request wakes
RESUME_MAX_AGE=3600  # the answer of a killed loop's refresh older than this is not acted on
NEEDS_LABEL=needs-agent
HOLD_LABEL=hold            # a person's or agent's: the shepherd never writes it
AUTO_HOLD_LABEL=hold-auto  # the shepherd's own: it puts it on and takes it off, and nothing else does
WATCH_LABEL=shepherd
REVIEW_MARKER='<!-- review:start -->'   # the first comment of a reviewer
FIRST_MARKER='<!-- pr-shepherd:hold-auto -->'   # the first comment of the shepherd's own hold
# The checks that decide whether CI ran: the jobs of ci.yml (the sharded ones
# carry a suffix) and the aggregate build-test. dco is the other required check.
# tools/pr-shepherd.tests.sh checks this against ci.yml.
CI_JOBS='core-tests|api-tests|bot-server-gate|build-test'

REFRESH=${SHEPHERD_REFRESH:-$SCRIPT_DIR/pr-refresh.sh}
ROUTES=${SHEPHERD_ROUTES:-$SCRIPT_DIR/review-routes.txt}
SLEEP=${SHEPHERD_SLEEP:-sleep}

# Hold the operating system lock until the caller closes the pipe or the
# command exits. Git Bash uses native Windows Python.
LOCK_CODE='
import os, subprocess, sys
from contextlib import ExitStack

mode, path, *args = sys.argv[1:]
with ExitStack() as stack:
    for file in [path, *args] if mode == "hold" else [path]:
        lock = stack.enter_context(open(file, "a+b"))
        try:
            if os.name == "nt":
                import msvcrt
                msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                fcntl.flock(lock.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError:
            sys.exit(75)
    if mode == "run":
        sys.exit(subprocess.call(args))
    print("locked")
    sys.stdin.buffer.read(1)
'

say() { echo "pr-shepherd: $*" >&2; }
now() { echo "${SHEPHERD_NOW:-$(date +%s)}"; }

# ---- disk space -----------------------------------------------------------------

disk_free_gib() {
    "$PYTHON" -I -c 'import shutil, sys; print(shutil.disk_usage(sys.argv[1]).free // 1024**3)' "$DISK_ROOT"
}

# disk_due <key> — whether what <key> records is DISK_EVERY old (or never was)
disk_due() {
    local last=0
    [[ ! -f $STATE ]] || last=$(awk -v key="$1" '$1 == key { last = $2 } END { print last + 0 }' "$STATE")
    (($(now) - last >= DISK_EVERY))
}

# prune_worktrees — runs the umbrella's prune as a child, so that a signal to stop
# lets it finish (a prune stopped half way can leave half a worktree). DIR/pruning
# keeps a second one out, also while one of a killed shepherd still runs.
prune_worktrees() {
    local marker=$DIR/pruning logfile=$LOGS/prune-worktrees.log pid='' child summary common code=0
    if ! (set -o noclobber && echo $$ >"$marker") 2>/dev/null; then
        read -r pid <"$marker" 2>/dev/null || pid=''
        if alive "$pid" pr-shepherd; then
            say "a prune is already running (process $pid)"
            return 0
        fi
        rm -f "$marker"   # left by a shepherd that was killed
        (set -o noclobber && echo $$ >"$marker") 2>/dev/null || return 0
    fi
    state_put disk:prune # before the run: one stopped half way is not started again at once
    common=$(git -C "$DISK_ROOT" rev-parse --path-format=absolute --git-common-dir 2>/dev/null) || common=$DISK_ROOT
    # shellcheck disable=SC2016  # the child bash expands its own arguments and status
    run_recorded "$marker" "$PYTHON" -I -u -c "$LOCK_CODE" run "$common/prune-worktrees.lock" \
        "$BASH" -c 'cd "$1" && SHEPHERD_UMBRELLA="$PWD" node tools/prune-worktrees.mjs --apply; exit $?' pr-shepherd-prune "$DISK_ROOT" \
        >"$logfile" 2>&1 </dev/null &
    child=$!
    echo "$child" >"$marker"
    await "$child" || code=$?
    rm -f "$marker"
    if ((code == 0)); then
        summary=$(grep -E '^removed [0-9]+ worktrees,' "$logfile" | tail -1)
        say "${summary%$'\r'} (log: $logfile)"
    elif ((code == 75)); then
        say "a prune is already running for this umbrella"
    else
        say "worktree prune failed (log: $logfile)"
        rate_limited "$logfile" && return 4
    fi
    return 0
}

check_disk() {
    local before after='' text
    if ! before=$(disk_free_gib); then
        say "could not measure free disk space on $DISK_ROOT"
        return 0
    fi
    before=${before%$'\r'}
    # Out of the critical range: the next fall into it is reported at once.
    if ((before >= WAKE_GIB)); then
        unset 'SENT[disk]'
        disk_due disk:wake || state_put_at disk:wake "$(($(now) - DISK_EVERY))"
    fi
    ((before < PRUNE_GIB)) || return 0
    if ! disk_due disk:prune; then
        after=$before
    elif [[ $DRY_RUN == 1 ]]; then
        say "$before GiB free (below $PRUNE_GIB GiB); would prune finished worktrees"
    elif [[ ! -f $DISK_ROOT/tools/prune-worktrees.mjs ]]; then
        say "$before GiB free; could not find the umbrella prune script (set SHEPHERD_UMBRELLA)"
    else
        say "$before GiB free (below $PRUNE_GIB GiB); pruning finished worktrees"
        prune_worktrees || return $?
    fi
    if [[ -z $after ]]; then
        if ! after=$(disk_free_gib); then
            say "could not measure free disk space after the prune check"
            return 0
        fi
        after=${after%$'\r'}
        say "$after GiB free after the prune check"
    fi
    if ((after >= WAKE_GIB)); then
        unset 'SENT[disk]'
        disk_due disk:wake || state_put_at disk:wake "$(($(now) - DISK_EVERY))"
    elif disk_due disk:wake; then
        state_put disk:wake
        text="$after GiB free (below $WAKE_GIB GiB) after the prune check"
        if [[ $MODE != loop ]]; then
            echo "DISK $text"
        elif [[ $DRY_RUN == 1 ]]; then
            emit_once disk DISK "$text"
        else
            emit DISK "$text"
        fi
    fi
    return 0
}

# ---- the state file: "<key> <epoch>" per line ---------------------------------

state_put() { state_put_at "$1" "$(now)"; }
state_put_at() { [[ $DRY_RUN == 1 ]] || echo "$1 $2" >>"$STATE"; }

state_prune() {
    [[ $DRY_RUN == 0 && -f $STATE ]] || return 0
    local cutoff quiet tmp=$STATE.$$
    cutoff=$(($(now) - KEEP_STATE))
    quiet=$(($(now) - KEEP_QUIET))
    awk -v cutoff="$cutoff" -v quiet="$quiet" '$1 ~ /^(track|over|open|ready|contract|quiet|held|watch|first|holding|reviewed):/ || $2 + 0 >= ($1 ~ /^(needs|cleared):/ ? quiet : cutoff)' "$STATE" >"$tmp" && mv "$tmp" "$STATE"
}

# ---- events, processes --------------------------------------------------------

stamp() { date -u -d "@$(now)" +%Y-%m-%dT%H:%M:%SZ; }

# emit <KIND> <text>... — one event of a loop: printed, and appended to the events
# file in one write so that a follower reads it whole and at once. A dry run only
# prints it.
emit() {
    local line
    line="$(stamp) $*"
    line=${line//[$'\r\n']/ }
    line=${line:0:4096}
    if [[ $DRY_RUN == 0 ]]; then
        if [[ -f $EVENTS ]] && (($(wc -c <"$EVENTS") >= EVENT_BYTES)); then
            mv -f "$EVENTS" "$EVENTS.1" || return 1
        fi
        printf '%s\n' "$line" >>"$EVENTS" || return 1
    fi
    echo "$line"
}

# emit_once <key> <KIND> <text>... — emit, unless this loop already said it.
emit_once() {
    local key=$1
    shift
    [[ -z ${SENT[$key]-} ]] || return 0
    SENT[$key]=1
    emit "$@"
}

# alive <pid> <text> — a process with that id runs and its command line holds the
# text (an id is used again after a reboot).
alive() {
    [[ $1 =~ ^[0-9]+$ ]] && kill -0 "$1" 2>/dev/null &&
        { tr '\0' ' ' <"/proc/$1/cmdline"; } 2>/dev/null | grep -qF -- "$2"
}

# await <pid> — waits for a child, also when a signal interrupts the wait;
# returns the child's status.
await() {
    local status
    while :; do
        wait "$1" 2>/dev/null
        status=$?
        kill -0 "$1" 2>/dev/null || return "$status"
    done
}

# A child whose parent dies before recording its PID never starts work.
run_recorded() {
    local marker=$1 recorded child=$BASHPID
    shift
    while :; do
        recorded=$(tail -1 "$marker" 2>/dev/null)
        [[ ${recorded%$'\r'} != "$child" ]] || break
        kill -0 "$$" 2>/dev/null || return 1
        sleep 0.1
    done
    exec "$@"
}

# nap <seconds> — between two passes; a signal to stop ends it.
nap() {
    ((STOP == 0)) || return 0
    $SLEEP "$1" &
    local sleeper=$!
    wait "$sleeper" 2>/dev/null
    ((STOP == 0)) || kill "$sleeper" 2>/dev/null
}

wait_for_prune() {
    local pruning=''
    if [[ -f $DIR/pruning ]]; then
        read -r pruning <"$DIR/pruning"
        while alive "$pruning" pr-shepherd; do sleep 1; done
    fi
}

# stop_loop — asks the loop on DIR to stop and waits until it has.
stop_loop() {
    local pid=''
    [[ ! -f $DIR/pid ]] || read -r pid <"$DIR/pid"
    if ! alive "$pid" pr-shepherd; then
        wait_for_prune
        local marker child
        for marker in "$DIR"/refreshing/*; do
            [[ -f $marker ]] || continue
            child=$(tail -1 "$marker")
            while alive "${child%$'\r'}" pr-shepherd || alive "${child%$'\r'}" "${REFRESH##*/}"; do sleep 1; done
        done
        say "no loop is running on $DIR"
        return 0
    fi
    say "asking the loop (process $pid) to stop; it finishes a running refresh or prune first"
    kill -TERM "$pid" 2>/dev/null
    while alive "$pid" pr-shepherd; do sleep 1; done
    say "stopped"
}

# The kernel releases this lock even after a hard kill. The PID file only tells
# --stop which shell to signal; it is never used to grant ownership.
take_dir() {
    local answer='' repo_key=${REPO,,}
    local repo_lock=${TMPDIR:-/tmp}/pr-shepherd-${repo_key//\//-}.lock
    coproc DIR_GUARD { "$PYTHON" -I -u -c "$LOCK_CODE" hold "$DIR/lock" "$repo_lock"; }
    GUARD_PID=$!
    GUARD_INPUT=${DIR_GUARD[1]-}
    if [[ -z $GUARD_INPUT || -z ${DIR_GUARD[0]-} ]] ||
        ! IFS= read -r -u "${DIR_GUARD[0]}" answer || [[ ${answer%$'\r'} != locked ]]; then
        say "could not lock $DIR: use --restart or --stop if a shepherd is running"
        exit 4
    fi
    LOCKED=1
    printf '%s\n' "$$" >"$DIR/pid.new" && mv -f "$DIR/pid.new" "$DIR/pid" || exit 3
}

# An error in the input file is nonfatal and repeated diagnostics are throttled
# even when the loop has been restarted.
event_hourly() {
    local key=$1
    shift
    disk_due "event:$key" || return 0
    state_put "event:$key"
    emit_once "event:$key" "$@"
    if [[ $DRY_RUN == 0 ]]; then unset "SENT[event:$key]"; fi
}

# read_wake_file — sets FILE_NAMED from DIR/wake-on-merge.
read_wake_file() {
    FILE_NAMED=()
    [[ -f $DIR/wake-on-merge ]] || return 0
    local line token tokens
    while IFS= read -r line || [[ -n $line ]]; do
        line=${line%$'\r'}
        line=${line#$'\xef\xbb\xbf'}
        line=${line%%\#[!0-9]*}   # a "#" that no number follows starts a comment
        line=${line//,/ }
        read -r -a tokens <<<"$line"
        for token in "${tokens[@]}"; do
            if [[ $token =~ ^#?0*[1-9][0-9]{0,8}$ && ${#token} -le 10 ]]; then
                FILE_NAMED+=("$((10#${token#\#}))")
            elif [[ $token != '#' ]]; then
                event_hourly list ERROR "wake-on-merge: not a pull request number: $token"
            fi
        done
    done <"$DIR/wake-on-merge"
}

# ---- the decision ---------------------------------------------------------------

# classify <json file> <PR>... — prints one line for each pull request, fields
# separated by US (\x1f); SHEPHERD_NAMED holds the --wake-on-merge numbers, and
# the GONE line of one that is not in the answer ends in "named" instead of auto:
#   PR number state detail action head-sha why auto
#   REC key            a fact to put in the state file (when this is no dry run)
#   HOLD number        seen for the first time: comment, then label it "hold-auto"
#   RELEASE number     take the shepherd's own "hold-auto" off (it proved the label is its own)
#   UNPROVEN number    "hold-auto" that nothing shows is its own: leave it, say so
# action: none | wake:<kind> | label:<kind> | refresh:<kind>, kind red, conflict, drop,
# noci, giveup.
classify() {
    local json=$1
    shift
    local routes=$ROUTES
    [[ $REPO == "$DEFAULT_REPO" ]] || routes=''
    "$PYTHON" -I - "$json" "$STATE" "$(now)" "$CI_JOBS" "$GRACE|$NOCI_AFTER|$BT_AFTER|$STUCK_AFTER|$IDLE_AFTER|$DROP_GRACE|$DROP_MAX_AGE|$RETRY_AFTER|$MAX_TRIES|$NEEDS_LABEL|$WATCH_LABEL|$UNQUEUED_AFTER|$UNMERGEABLE_AFTER|$HOLD_LABEL|$AHEAD_MAX|$((QUIET_AFTER * 60))|$REVIEW_MARKER|$AUTO_HOLD_LABEL|$FIRST_MARKER" "$routes" "$@" <<'PY'
import json, os, re, sys
from datetime import datetime, timezone

path, state_path, now, ci_jobs, knobs = sys.argv[1:6]
routes_path = sys.argv[6]
explicit = {int(a.lstrip('#')) for a in sys.argv[7:]}
named = {int(a) for a in os.environ.get('SHEPHERD_NAMED', '').split()}
now = int(now)
(grace, noci_after, bt_after, stuck_after, idle_after, drop_grace, drop_max, retry_after, max_tries,
 needs_label, watch_label, unqueued_after, unmergeable_after, hold_label, ahead_max, quiet_after,
 review_marker, auto_hold_label, first_marker) = knobs.split('|')
unqueued_after, unmergeable_after, ahead_max, quiet_after = map(int, (unqueued_after, unmergeable_after, ahead_max, quiet_after))
grace, noci_after, bt_after, stuck_after, idle_after, drop_grace, drop_max, retry_after, max_tries = map(
    int, (grace, noci_after, bt_after, stuck_after, idle_after, drop_grace, drop_max, retry_after, max_tries))
US = '\x1f'
sys.stdout.reconfigure(newline='\n')

ci_re = re.compile(r'^(%s)( \(|$)' % ci_jobs)
dco_re = re.compile(r'^dco$', re.I)

def load_routes(path):
    if not path:
        return [], 'no routes for this repository'
    try:
        with open(path, encoding='utf-8-sig') as f:
            rows = [line.strip().split('\t', 1) for line in f if line.strip() and not line.lstrip().startswith('#')]
        if rows:
            return [(re.compile(pattern), reason) for pattern, reason in rows], ''
    except (OSError, ValueError, re.error):
        pass
    return [], 'the routes could not be read'

routes, route_error = load_routes(routes_path)

def route_for(pr):
    if route_error:
        return 'route architect (%s)' % route_error
    files = pr.get('files')
    if not files or not files['nodes']:
        return 'route architect (its files could not be read)'
    for pattern, reason in routes:
        for node in files['nodes']:
            if pattern.search(node['path']):
                return 'route architect (%s: %s)' % (reason, node['path'])
    if files['pageInfo']['hasNextPage']:
        return 'route architect (more changed files than the poll could read)'
    if any(node['changeType'] == 'RENAMED' for node in files['nodes']):
        return 'route architect (GitHub lists only the new path of renamed files)'
    return 'route reviewer'

def built_by(pr):
    body = pr.get('body') or ''
    said = re.search(r'(?im)^[ \t]*built[ -]by:[ \t]*(claude|codex)\b', body)
    if said:
        return said.group(1).lower()
    for node in reversed(pr.get('builderCommits', {}).get('nodes', [])):
        for line in re.findall(r'(?im)^co-authored-by:.*$', node['commit']['message']):
            if re.search(r'claude|anthropic', line, re.I):
                return 'claude'
            if re.search(r'codex|openai', line, re.I):
                return 'codex'
    return 'claude' if 'Generated with [Claude Code]' in body else 'unknown'

def ready(pr, number, sha, why, auto):
    builder = built_by(pr)
    other = {'claude': ', review with codex', 'codex': ', review with claude'}.get(builder, '')
    why = '%s; %s; built by %s%s' % (why, route_for(pr), builder, other)
    out('PR', number, 'READY', why, 'wake:ready', sha, why, '1' if auto else '0')

state = {}
over = set()
try:
    with open(state_path, encoding='utf-8') as f:
        for line in f:
            key, _, when = line.strip().partition(' ')
            if key and when.isdigit():
                state.setdefault(key, []).append(int(when))
                kind, _, number = key.partition(':')
                if kind == 'over':
                    over.add(number)
                elif kind == 'open':
                    over.discard(number)
except FileNotFoundError:
    pass

def epoch(text):
    return int(datetime.strptime(text, '%Y-%m-%dT%H:%M:%SZ').replace(tzinfo=timezone.utc).timestamp())

def clean(text):
    return re.sub(r'[\x00-\x1f]+', ' ', str(text)).strip()

def out(*fields):
    print(US.join(clean(x) for x in fields))

def short(sha):
    return sha[:7]

# A loop remembers the pull requests it saw held, and the ones it has reported as
# merged or closed (#5975).
loop = os.environ.get('SHEPHERD_LOOP') == '1'
def reported(number):
    return str(number) in over

RED = ('FAILURE', 'TIMED_OUT', 'STARTUP_FAILURE')
CONTRACT = 'client-contract'   # not required: the engine change against the client

def check_nodes(commit):
    rollup = commit['statusCheckRollup'] if commit else None
    return [n for n in (rollup['contexts']['nodes'] if rollup else []) if n and ('name' in n or 'context' in n)]

# (name, green, red) of one check run or status context.
def judge(node):
    if 'name' in node:
        done = node['status'] == 'COMPLETED'
        conclusion = node['conclusion'] or ''
        return node['name'], done and conclusion in ('SUCCESS', 'NEUTRAL', 'SKIPPED'), done and conclusion in RED
    return node['context'], node['state'] == 'SUCCESS', node['state'] in ('FAILURE', 'ERROR')

# 'ready' when the head is green, 'contract' when only client-contract keeps it
# from that by being red, '' otherwise. build-test and dco have to be there.
def green_verdict(commit, sha):
    if not commit or commit['oid'] != sha or not commit['statusCheckRollup']:
        return ''
    if commit['statusCheckRollup']['contexts'].get('pageInfo', {}).get('hasNextPage'):
        return ''
    nodes = check_nodes(commit)
    checks = [judge(n) for n in nodes]
    succeeded = {n['name'] for n in nodes if 'name' in n and n['status'] == 'COMPLETED' and n['conclusion'] == 'SUCCESS'}
    succeeded |= {n['context'] for n in nodes if 'context' in n and n['state'] == 'SUCCESS'}
    if 'build-test' not in succeeded or not any(dco_re.match(n) for n in succeeded):
        return ''
    rest = [(name, green, red) for name, green, red in checks if not green]
    if not rest:
        return 'ready'
    return 'contract' if all(name == CONTRACT and red for name, green, red in rest) else ''
tracked = {int(k.split(':')[1]) for k in state if k.startswith('track:')} if loop else set()
if explicit:
    tracked &= explicit | named

try:
    with open(path, encoding='utf-8') as f:
        data = json.load(f)
    pages = data if isinstance(data, list) else [data]
    prs = [p['data']['repository']['pullRequests'] for p in pages]
except (OSError, ValueError, KeyError, TypeError):
    # An answer with errors and no data: a rate limit (4) or something else (2).
    text = ''
    try:
        pages = data if isinstance(data, list) else [data]
        text = json.dumps([p.get('errors', '') for p in pages])
    except (NameError, AttributeError):
        pass
    print(text or 'the answer holds no pull requests', file=sys.stderr)
    sys.exit(4 if re.search(r'rate[ _-]?limit|abuse detection|HTTP 429', text, re.I) else 2)
seen_numbers = set()
for pr in (node for page in prs for node in page['nodes']):
    num = pr['number']
    if num in seen_numbers:
        continue
    seen_numbers.add(num)
    if explicit and num not in explicit and num not in named:
        continue
    labels = {n['name'] for n in pr['labels']['nodes']}
    # On a draft "hold" changes nothing (#204): it is the builder's either way.
    # "hold" is a person's or an agent's; "hold-auto" is the shepherd's own. Both
    # pause the shepherd, but only the second is ever written or removed by it.
    manual_hold = hold_label in labels
    own_hold = auto_hold_label in labels
    held = (manual_hold or own_hold) and not pr['isDraft']
    if loop and reported(num):
        out('REC', 'open:%d' % num)
    if loop and (manual_hold or own_hold) and 'track:%d' % num not in state:
        out('REC', 'track:%d' % num)
    auto = pr['autoMergeRequest'] is not None
    queue = pr['mergeQueueEntry']
    sha = pr['headRefOid']
    conflicting = pr['mergeable'] == 'CONFLICTING' or pr['mergeStateStatus'] == 'DIRTY'
    commit = pr['commits']['nodes'][0]['commit'] if pr['commits']['nodes'] else None
    comments = '\n'.join(c['body'] for c in pr['comments']['nodes'])
    # A review has started: seen once, remembered when the comment leaves the page.
    reviewed = 'reviewed:%d' % num in state
    if not reviewed and any(c['body'].lstrip().startswith(review_marker) for c in pr['comments']['nodes']):
        out('REC', 'reviewed:%d' % num)
        reviewed = True
    review_unknown = not reviewed and pr['comments']['pageInfo']['hasPreviousPage']
    # Put under "hold-auto" the first time it is seen (#204), so that nothing
    # refreshes or labels it while it waits for its reviewer. A pull request that
    # is out of draft waits for the grace period: auto-merge may still be on its way.
    # The shepherd's comment that starts with first_marker is written before the
    # label and stays on GitHub: it is how a later loop with no state file knows
    # that this decision was taken, and that the label is the shepherd's own.
    marked = any(c['body'].lstrip().startswith(first_marker) for c in pr['comments']['nodes'])
    history_unknown = pr['comments']['pageInfo']['hasPreviousPage'] and not marked
    if marked and 'first:%d' % num not in state:
        out('REC', 'first:%d' % num)
    seen = marked or 'first:%d' % num in state
    placing_hold = False
    if not seen and not history_unknown and (pr['isDraft'] or not commit
                                             or now - max(epoch(commit['committedDate']), epoch(pr['updatedAt'])) >= grace):
        if (not auto and queue is None and not pr['timelineItems']['nodes'] and not reviewed and not review_unknown
                and not labels & {hold_label, auto_hold_label, needs_label, watch_label}):
            out('HOLD', num)
            placing_hold = True
        else:
            out('REC', 'first:%d' % num)
    # Its own "hold-auto" comes off once the pull request is asked to merge: whoever
    # did that may not know of the label. Only the label that bears the shepherd's
    # name is ever removed, and only when it can show it put it there (its comment
    # or its own record); otherwise the label stays and the session is told.
    if own_hold and not pr['isDraft'] and (auto or queue is not None or pr['timelineItems']['nodes']):
        if marked or 'holding:%d' % num in state:
            out('RELEASE', num)
        else:
            out('UNPROVEN', num)

    if loop and not held and not placing_hold and needs_label not in labels and not pr['isDraft'] and (
            queue is None or queue['state'] == 'UNMERGEABLE'):
        out('LIVE', num, sha)

    # The last queue event: a removal the queue made, not one a person made.
    drop_at = None
    events = pr['timelineItems']['nodes']
    if events and events[0]['__typename'] == 'RemovedFromMergeQueueEvent':
        reason = (events[0].get('reason') or '').lower()
        if any(word in reason for word in ('fail', 'conflict', 'timeout', 'timed_out')):
            drop_at = epoch(events[0]['createdAt'])
    dropped = drop_at is not None and now - drop_at <= drop_max

    # An UNMERGEABLE entry handed to pr-refresh.sh takes it out of the queue to
    # push (#5831). Until it is seen queued or with auto-merge again, or label_pr
    # has handed it to an agent, its removal is not a person's: a refresh stopped
    # half way must not go unnoticed.
    def latest(prefix):
        return max((max(v) for k, v in state.items() if k.startswith(prefix)), default=0)
    tried = latest('try:unmergeable:%d:' % num)
    handled = tried > latest('back:%d:' % num) and now - tried <= drop_max
    if handled and (auto or (queue is not None and str(queue['state']).upper() != 'UNMERGEABLE')):
        out('REC', 'back:%d:%s' % (num, sha))
    stranded = (handled and not auto and queue is None and not dropped and not pr['isDraft']
                and bool(events) and events[0]['__typename'] == 'RemovedFromMergeQueueEvent')
    # When our push was refused after the dequeue, 0 when it was not.
    rejected_at = latest('rejected:unmergeable:%d:' % num)
    rejected_at = rejected_at if stranded and rejected_at >= tried else 0
    watched = (not pr['isDraft']) and (auto or queue is not None or watch_label in labels or dropped or stranded)
    watched_anyway = watched
    if explicit or num in named:
        watched = True
    # Not watched, but open and not a draft: only one thing is looked for, a green
    # pull request that nobody queued (#173). Labels needs-agent and hold opt out.
    # A pull request taken out of the queue by a person, or dropped long ago, was
    # left alone on purpose.
    removed_before = bool(events) and events[0]['__typename'] == 'RemovedFromMergeQueueEvent'
    may_be_unqueued = (not pr['isDraft'] and not removed_before
                       and needs_label not in labels and hold_label not in labels)
    probe = not watched and may_be_unqueued
    # A --wake-on-merge pull request keeps this look too (naming it takes nothing
    # away): a session would otherwise wait for a merge nobody asked for.
    probe_named = num in named and not watched_anyway and may_be_unqueued

    # Time both agent labels before deciding whether to act on the pull request;
    # and a draft that is red or in conflict, which is its builder's (#203).
    agent_label = needs_label if needs_label in labels else hold_label if held else None  # either hold reads as "hold"
    red_draft = agent_label is None and pr['isDraft'] and (conflicting or any(judge(n)[2] for n in check_nodes(commit)))
    verdict = green_verdict(commit, sha) if pr['isDraft'] and agent_label is None and not conflicting else ''
    if red_draft and verdict != 'contract':
        agent_label = 'red draft'
    needs_key = 'needs:%d:%s' % (num, sha)
    since = max(state.get(needs_key, [0]))
    timing = since > max(state.get('cleared:%d:%s' % (num, sha), [0]))
    if agent_label is None:
        if timing:
            out('REC', 'cleared:%d:%s' % (num, sha))
    elif (red_draft or not pr['isDraft']) and (queue is None or str(queue['state']).upper() == 'UNMERGEABLE'):
        if not timing:
            since = now
            out('REC', needs_key)
        idle = now - max([since] + [epoch(c['updatedAt']) for c in pr['comments']['nodes']])
        if idle >= quiet_after and 'quiet:%d:%s' % (num, sha) not in state:
            reason = '%s, no activity for %d min' % (agent_label, idle // 60)
            word = 'DRAFT-RED' if red_draft else 'NEEDS-AGENT'
            out('PR', num, word, reason + ' (no new commit or comment: check its agent, which may still be at work)',
                'wake:quiet', sha, reason, '1' if auto else '0')
            continue

    # A manual hold from before rollout may be all that records an active review.
    if (not pr['isDraft'] and not manual_hold and not reviewed
            and not auto and queue is None and not events
            and not labels & {needs_label, watch_label} and not conflicting
            and 'ready:%d:%s' % (num, sha) not in state
            and green_verdict(commit, sha) == 'ready'
            and now - max(epoch(commit['committedDate']), epoch(pr['updatedAt'])) >= grace):
        if review_unknown:
            if 'review-unknown:%d:%s' % (num, sha) not in state:
                why = 'green; check older comments for a review start before assigning a reviewer'
                out('PR', num, 'WAITING', why, 'wake:review-unknown', sha, why, '0')
        else:
            why = 'green, out of draft, no reviewer: start one (%s)' % short(sha)
            ready(pr, num, sha, why, auto)
        continue

    if placing_hold and not pr['isDraft']:
        continue

    if held:
        key = 'held:%d:%s' % (num, sha)
        if conflicting and key not in state:
            out('REC', key)
            out('PR', num, 'HELD', 'conflicts with main; the holder refreshes', 'none', sha, '', '0')
        continue

    if verdict and '%s:%d:%s' % (verdict, num, sha) not in state:
        if verdict == 'ready':
            if review_unknown:
                if 'review-unknown:%d:%s' % (num, sha) not in state:
                    why = 'green draft; check older comments for a review start before assigning a reviewer'
                    out('PR', num, 'WAITING', why, 'wake:review-unknown', sha, why, '0')
            elif not reviewed:
                why = 'draft is green: ready for review (%s)' % short(sha)
                ready(pr, num, sha, why, auto)
        else:
            why = 'draft is green but client-contract is red: its log says which side broke (%s)' % short(sha)
            out('PR', num, 'DRAFT-RED', why, 'wake:contract', sha, why, '1' if auto else '0')
        continue

    if not watched and not probe:
        continue

    # When the head commit reached GitHub: the commit date, or the last update of
    # the pull request (a push, auto-merge being switched on) if later: a commit
    # made earlier and pushed now is not old.
    pushed = max(epoch(commit['committedDate']), epoch(pr['updatedAt'])) if commit else now
    age = now - pushed

    def done(kind):
        return ('<!-- pr-shepherd:%s:%s -->' % (kind, sha)) in comments or ('labelled:%s:%d:%s' % (kind, num, sha)) in state

    def tries(kind, extra=''):
        # A try lost with a killed loop (resume:) is neither counted nor waited for.
        key = '%s:%d:%s%s' % (kind, num, sha, extra)
        made, lost = state.get('try:' + key, []), state.get('resume:' + key, [])
        last = max(made, default=0)
        return max(len(made) - len(lost), 0), 0 if max(lost, default=-1) >= last else last

    def result(state_word, detail, action='none', why=''):
        out('PR', num, state_word, detail, action, sha, why, '1' if auto else '0')

    if pr['isDraft']:
        result('WAITING', '(draft)')
        continue
    if queue is not None:
        if str(queue['state']).upper() == 'UNMERGEABLE':
            # The queue cannot build it (a conflict with main or with the entries
            # ahead of it, or a failed merge). It may clear on its own: act when seen
            # on two passes at least UNMERGEABLE_AFTER seconds apart.
            key = 'unmergeable:%d:%s' % (num, sha)
            first = min(state.get(key, [now]))
            if key not in state:
                out('REC', key)
            waited = now - first
            n, last = tries('unmergeable')
            ahead = (queue.get('position') or 1) > 1 and pr['mergeable'] != 'CONFLICTING'
            if needs_label in labels:
                result('NEEDS-AGENT', '(labelled %s, an agent has it)' % needs_label)
            elif done('unmergeable'):
                result('UNMERGEABLE', '(reported for %s)' % short(sha))
            elif waited < unmergeable_after:
                result('UNMERGEABLE', '(queue entry UNMERGEABLE, first seen %d s ago)' % waited)
            elif ahead and waited < ahead_max:
                result('UNMERGEABLE', '(no conflict with main: waiting for the entries ahead of it)')
            elif n >= max_tries:
                result('UNMERGEABLE', 'refreshed %d times without effect' % n, 'label:unmergeable', 'its merge queue entry is UNMERGEABLE and pr-refresh.sh did not clear it')
            elif n and now - last < retry_after:
                result('UNMERGEABLE', '(pr-refresh ran %d s ago)' % (now - last))
            else:
                result('UNMERGEABLE', 'queue entry UNMERGEABLE for %d s' % waited, 'refresh:unmergeable', 'its merge queue entry is UNMERGEABLE (%d s)' % waited)
            continue
        result('MERGING', '(queue %s, position %s)' % (str(queue['state']).lower(), queue.get('position')))
        continue
    if needs_label in labels:
        result('NEEDS-AGENT', '(labelled %s, an agent has it)' % needs_label)
        continue
    if stranded:
        # The push that beat ours may have resolved the conflict (#5878). Its
        # pusher gets as long as any unqueued pull request to queue it again; it
        # stays tracked, since nothing else would ever look at it.
        if rejected_at and not conflicting and now - max(rejected_at, pushed) < unqueued_after:
            result('WAITING', '(out of the queue after a rejected refresh push: %d min to be queued again)' % (unqueued_after // 60))
            continue
        result('DROPPED', 'left the merge queue during a refresh and was not queued again', 'label:refresh', 'it left the merge queue while pr-refresh.sh was refreshing it and was not queued again')
        continue

    contexts = {}
    for node in check_nodes(commit):
        if 'name' in node:
            contexts[node['name']] = ('check', node['status'], node['conclusion'] or '')
        else:
            contexts[node['context']] = ('status', node['state'], '')
    required = {n: v for n, v in contexts.items() if ci_re.match(n) or dco_re.match(n)}
    failed = sorted(n for n, (kind, status, conclusion) in required.items()
                    if (kind == 'check' and conclusion in ('FAILURE', 'TIMED_OUT', 'STARTUP_FAILURE'))
                    or (kind == 'status' and status in ('FAILURE', 'ERROR')))
    running = sorted(n for n, (kind, status, conclusion) in required.items()
                     if (kind == 'check' and status != 'COMPLETED') or (kind == 'status' and status in ('PENDING', 'EXPECTED')))
    ci_present = [n for n in required if ci_re.match(n)]
    dco_present = any(dco_re.match(n) for n in required)
    names = ', '.join(failed[:8]) + (' and %d more' % (len(failed) - 8) if len(failed) > 8 else '')

    green = (not failed and not running and not queue and not auto
             and required.get('build-test', ('', '', ''))[2] == 'SUCCESS'
             and required.get('dco', ('', '', ''))[2] in ('SUCCESS', 'SKIPPED', 'NEUTRAL'))
    unqueued = green and age >= unqueued_after

    if probe or (probe_named and unqueued and not conflicting):
        if unqueued:
            if done('unqueued'):
                result('UNQUEUED', '(reported for %s)' % short(sha))
            else:
                result('UNQUEUED', 'green for %d min, auto-merge off, not queued' % (age // 60), 'label:unqueued', 'it is green (%d min) but auto-merge is off and it is not in the merge queue; nobody has asked for it to merge' % (age // 60))
        continue

    if conflicting:
        n, last = tries('conflict')
        if done('refresh'):
            result('CONFLICT', '(reported for %s)' % short(sha))
        elif n >= max_tries:
            result('CONFLICT', 'refreshed %d times without effect' % n, 'label:refresh', 'it conflicts with main and pr-refresh.sh did not clear it')
        elif n and now - last < retry_after:
            result('CONFLICT', '(pr-refresh ran %d s ago)' % (now - last))
        else:
            result('CONFLICT', 'conflicts with main; no CI run starts', 'refresh:conflict', 'it conflicts with main')
        continue

    if failed:
        what = 'failed: ' + names
        n, last = tries('red')
        if done('red'):
            result('RED', what + ' (reported for %s)' % short(sha))
        elif n >= max_tries:
            result('RED', what, 'label:red', 'it is still red after pr-refresh.sh ran %d times: %s' % (n, names))
        elif n and now - last < retry_after:
            result('RED', what + ' (pr-refresh ran %d s ago)' % (now - last))
        else:
            result('RED', what + (' (auto-merge on)' if auto else ''), 'refresh:red', names)
        continue

    if dropped and not auto:
        if now - drop_at < drop_grace:
            result('WAITING', '(left the queue %d s ago; rechecking)' % (now - drop_at))
            continue
        extra = ':%d' % drop_at
        n, last = tries('drop', extra)
        if done('refresh'):
            result('DROPPED', '(reported for %s)' % short(sha))
        elif n >= max_tries:
            result('DROPPED', 'refreshed %d times without effect' % n, 'label:refresh', 'the merge queue dropped it and pr-refresh.sh did not get it back in')
        elif n and now - last < retry_after:
            result('DROPPED', '(pr-refresh ran %d s ago)' % (now - last))
        else:
            result('DROPPED', 'removed from the merge queue', 'refresh:drop' + extra, 'the merge queue dropped it')
        continue

    if age < grace:
        result('WAITING', '(%d s since the push; grace %d s)' % (age, grace))
        continue

    # No CI run: CI never started, or dco never did (a side workflow such as
    # submit-nuget ran and left the pull request blocked).
    if auto or watch_label in labels:
        missing = []
        if not ci_present:
            missing.append('CI')
        if not dco_present:
            missing.append('dco')
        if missing and age >= noci_after:
            if done('noci'):
                result('NO-CI', '(reported for %s)' % short(sha))
            else:
                result('NO-CI', '%s never started (%d min since the push)' % (' and '.join(missing), age // 60), 'label:noci', 'CI never started for %s (%s missing)' % (short(sha), ' and '.join(missing)))
            continue
        if missing:
            result('WAITING', '(%s not started, %d s since the push)' % (' and '.join(missing), age))
            continue
        if not running and 'build-test' not in required:
            key = 'btwait:%d:%s' % (num, sha)
            first = min(state.get(key, [now]))
            if key not in state:
                out('REC', key)
            if now - first >= bt_after:
                if done('noci'):
                    result('NO-CI', '(reported for %s)' % short(sha))
                else:
                    result('NO-CI', 'build-test never reported although the CI jobs finished', 'label:noci', 'CI never started for %s (build-test never reported although every CI job finished)' % short(sha))
                continue
            result('WAITING', '(CI jobs done, waiting for build-test, %d s)' % (now - first))
            continue

    if running:
        result('WAITING', '(running: %s)' % ', '.join(running[:4]))
    elif auto and age >= stuck_after and required.get('build-test', ('', '', ''))[2] == 'SUCCESS':
        # Green, auto-merge on and still no queue entry: GitHub queues at once, so
        # something holds it (a branch out of date, a lost event). pr-refresh.sh
        # brings it up to date and sets auto-merge again; if that does not help,
        # an agent looks.
        n, last = tries('stuck')
        if done('refresh'):
            result('STUCK', '(reported for %s)' % short(sha))
        elif n >= max_tries:
            result('STUCK', 'green for %d min, auto-merge on, never queued' % (age // 60), 'label:refresh', 'it is green with auto-merge on but was never queued (%d min), and pr-refresh.sh did not get it queued' % (age // 60))
        elif n and now - last < retry_after:
            result('STUCK', '(pr-refresh ran %d s ago)' % (now - last))
        else:
            result('STUCK', 'green for %d min, auto-merge on, never queued' % (age // 60), 'refresh:stuck', 'it is green and never queued')
    elif auto:
        result('WAITING', '(green; auto-merge on, not queued yet)')
    elif watch_label in labels and age >= idle_after and required.get('build-test', ('', '', ''))[2] == 'SUCCESS':
        # Opted in with the label, green, and nobody has set auto-merge: say so
        # once. It never sets auto-merge itself (that is a person's decision).
        if done('idle'):
            result('IDLE', '(reported for %s)' % short(sha))
        else:
            result('IDLE', 'green for %d min, auto-merge off' % (age // 60), 'label:idle', 'it is green and has the label %s, but auto-merge is off (%d min)' % (watch_label, age // 60))
    else:
        result('OK', '(green; auto-merge off)')

for num in sorted((explicit | named | tracked) - seen_numbers):
    if loop and reported(num):
        continue
    out('PR', num, 'GONE', '(not open)', 'none', '', '', 'named' if num in named or num in tracked else '0')
PY
}

# ---- what is written to GitHub --------------------------------------------------

rate_limited() {
    grep -qiE 'rate[ _-]?limit|abuse detection|retry-after|HTTP 429' "$@"
}

# ensure_label <name> <color> <description> — creates it once in this run.
declare -A LABEL_READY=()
ensure_label() {
    [[ -z ${LABEL_READY[$1]-} ]] || return 0
    gh label create "$1" -R "$REPO" --color "$2" --description "$3" </dev/null >/dev/null 2>"$ERR" || {
        rate_limited "$ERR" && return 4
    }
    LABEL_READY[$1]=1
}

# hold_pr <PR> — the shepherd's own label on a pull request seen for the first time.
# Two writes, in this order: the comment that starts with FIRST_MARKER, then the
# label. The comment is what a later loop with no state file reads to know that this
# was decided and that the label is ours, so a failed comment writes nothing and is
# tried again, while a failed label leaves the pull request unheld and is not (a
# label that is missing next time looks the same as one somebody removed). The
# label is only ever added, and only this label is ever removed: "hold" is
# somebody else's, so nobody's replacement of it can be taken away by a late write.
hold_pr() {
    local pr=$1 body
    if [[ $DRY_RUN == 1 ]]; then
        say "would label #$pr $AUTO_HOLD_LABEL (first sight)"
        return 0
    fi
    ensure_label "$AUTO_HOLD_LABEL" FBCA04 "Put on by pr-shepherd while a new pull request waits for its reviewer; it takes the label off once the pull request is asked to merge. Do not use it by hand: use hold" ||
        return $?
    body="$FIRST_MARKER
**pr-shepherd** saw this pull request for the first time and put the label \`$AUTO_HOLD_LABEL\` on it, so that nothing refreshes it while it waits for its reviewer. It takes the label off once the pull request is asked to merge. This comment is the record of that decision: if the label is removed by hand it is not put back. To hold a pull request yourself use the label \`$HOLD_LABEL\`, which the shepherd never removes."
    if ! gh api -X POST "repos/$REPO/issues/$pr/comments" -f "body=$body" </dev/null >/dev/null 2>"$ERR"; then
        say "could not comment on #$pr to record its hold: $(head -c 200 "$ERR" | tr '\n' ' ')"
        rate_limited "$ERR" && return 4
        return 0
    fi
    state_put "first:$pr"
    state_put "track:$pr"
    $SLEEP 1
    if ! gh api -X POST "repos/$REPO/issues/$pr/labels" -f "labels[]=$AUTO_HOLD_LABEL" </dev/null >/dev/null 2>"$ERR"; then
        say "could not label #$pr $AUTO_HOLD_LABEL after recording it; it stays unheld: $(head -c 200 "$ERR" | tr '\n' ' ')"
        rate_limited "$ERR" && return 4
        [[ $MODE != loop ]] || emit_once "unheld:$pr" ERROR "could not put $AUTO_HOLD_LABEL on #$pr; it is not held, and the shepherd will not try again"
        return 0
    fi
    state_put "holding:$pr"
    say "labelled #$pr $AUTO_HOLD_LABEL (first sight)"
    $SLEEP 1
}

# release_pr <PR> — takes the shepherd's own label off a pull request that was asked
# to merge. classify only asks for it when the pull request carries the comment (or
# the state file the record) that shows the shepherd put the label there. A failed
# write is tried again by the next pass.
release_pr() {
    local pr=$1
    if [[ $DRY_RUN == 1 ]]; then
        say "would remove $AUTO_HOLD_LABEL from #$pr (it was asked to merge)"
        return 0
    fi
    if ! gh api -X DELETE "repos/$REPO/issues/$pr/labels/$AUTO_HOLD_LABEL" </dev/null >/dev/null 2>"$ERR"; then
        say "could not remove $AUTO_HOLD_LABEL from #$pr: $(head -c 200 "$ERR" | tr '\n' ' ')"
        rate_limited "$ERR" && return 4
        return 0
    fi
    say "removed $AUTO_HOLD_LABEL from #$pr (it was asked to merge)"
    $SLEEP 1
}

# unproven_pr <PR> — the label that bears the shepherd's name is on a pull request
# that was asked to merge, but nothing shows the shepherd put it there (no comment
# in the poll, no record). It is left alone, and said once.
unproven_pr() {
    local pr=$1
    say "left $AUTO_HOLD_LABEL on #$pr: no comment of the shepherd's shows it put the label there"
    [[ $MODE != loop ]] || emit_once "unproven:$pr" ERROR "$AUTO_HOLD_LABEL on #$pr is not provably the shepherd's own: left on; remove it by hand if it is yours"
}

# label_pr <PR> <kind> <head sha> <why> <auto> — the label, then one comment with
# a hidden marker, once for each head commit and kind. Sets NOTE.
label_pr() {
    local pr=$1 kind=$2 sha=$3 why=$4 auto=$5 body
    if [[ $DRY_RUN == 1 ]]; then
        NOTE="would label $NEEDS_LABEL and comment: $why"
        WOKEN+=("$pr")
        [[ $MODE != loop ]] || emit_once "wake:$pr:$kind:$sha" WAKE "$pr" "$why"
        return 0
    fi
    if grep -qF "labelled:${kind%%:*}:$pr:$sha " "$STATE" 2>/dev/null; then
        NOTE="already labelled $NEEDS_LABEL on this head"
        return 0
    fi
    ensure_label "$NEEDS_LABEL" D93F0B "An agent must look at this pull request (red check, unresolved conflict or CI that never started)" ||
        return $?
    if ! gh api -X POST "repos/$REPO/issues/$pr/labels" -f "labels[]=$NEEDS_LABEL" </dev/null >/dev/null 2>"$ERR"; then
        NOTE="could not label: $(head -c 200 "$ERR" | tr '\n' ' ')"
        rate_limited "$ERR" && return 4
        return 1
    fi
    WOKEN+=("$pr")
    state_put "labelled:${kind%%:*}:$pr:$sha"
    [[ $MODE != loop ]] || emit WAKE "$pr" "$why"
    state_put "needs:$pr:$sha"   # the quiet timer runs from the label
    # An agent has it now: what happens to it next is no refresh stopped half way.
    state_put "back:$pr:$sha"
    body="<!-- pr-shepherd:${kind%%:*}:$sha -->
**needs-agent**: $why (head commit \`${sha:0:7}\`)."
    if [[ $auto == 1 ]]; then
        body+=$'\n\nAuto-merge is still on. It does not queue this pull request while it is in this state.'
    fi
    body+=$'\n\n'"Added by \`tools/pr-shepherd.sh\`; it comments once for each head commit. Remove the label \`$NEEDS_LABEL\` when its agent has finished; the agent is timed while the label is on."
    $SLEEP 1
    if gh api -X POST "repos/$REPO/issues/$pr/comments" -f "body=$body" </dev/null >/dev/null 2>"$ERR"; then
        NOTE="labelled $NEEDS_LABEL and commented"
    else
        NOTE="labelled $NEEDS_LABEL; the comment failed: $(head -c 200 "$ERR" | tr '\n' ' ')"
        rate_limited "$ERR" && return 4
    fi
    $SLEEP 1
}

# refresh_pr <PR> <kind> <head sha> <why> <auto> — pr-refresh.sh decides: a push,
# a re-run or a re-enqueue is a REFRESHED; anything it cannot fix is labelled,
# as is an UNMERGEABLE queue entry it finds no conflict with main for.
# Sets STATE_WORD and NOTE.
refresh_pr() {
    local pr=$1 kind=$2 sha=$3 why=$4 auto=$5 key child marker=$DIR/refreshing/$1
    key=${kind%%:*}
    if [[ $DRY_RUN == 1 ]]; then
        NOTE="would run pr-refresh.sh --rerun-flaky $pr"
        return 0
    fi
    # try:<kind>:<pr>:<sha>[:<drop time>]: classify counts these (a drop's kind
    # carries the time of the drop after a colon).
    state_put "try:$key:$pr:$sha${kind#"$key"}"
    # A child that is waited for, with a marker: a signal to stop lets it finish,
    # and a loop that is killed leaves what the next one needs (resume_refreshes).
    printf '%s\n' "$kind" "$sha" "$why" "$auto" "$(now)" >"$marker"
    : >"$LOGS/refresh-$pr.out"
    local refresh_tmp=$LOGS/refresh-$pr
    mkdir -p "$refresh_tmp" || return 1
    rm -f "$refresh_tmp/pr-refresh-logs/"*.log
    TMPDIR="$refresh_tmp" run_recorded "$marker" "$REFRESH" --rerun-flaky "$pr" >"$LOGS/refresh-$pr.out" 2>"$LOGS/refresh-$pr.log" </dev/null &
    child=$!
    echo "$child" >>"$marker"
    local result=0
    await "$child" || result=$?
    if rate_limited "$LOGS/refresh-$pr.log" "$refresh_tmp/pr-refresh-logs"/*.log 2>/dev/null; then
        state_put "resume:$key:$pr:$sha${kind#"$key"}"
        rm -f "$marker"
        return 4
    fi
    if ((STOP)) && [[ ! -s $LOGS/refresh-$pr.out ]]; then
        # The signal reached pr-refresh.sh too: it did not finish, so no try.
        state_put "resume:$key:$pr:$sha${kind#"$key"}"
        NOTE="stopped before pr-refresh.sh answered"
    else
        apply_refresh "$pr" "$kind" "$sha" "$why" "$auto" || result=$?
    fi
    rm -f "$marker"
    ((result != 4)) || return 4
}

# apply_refresh <PR> <kind> <head sha> <why> <auto> — acts on what pr-refresh.sh
# answered.
apply_refresh() {
    local pr=$1 kind=$2 sha=$3 why=$4 auto=$5 out line word detail key mark=refresh
    key=${kind%%:*}
    # A queue entry's label has its own kind: another one must not hide it.
    [[ $key != unmergeable ]] || mark=unmergeable
    out=$(<"$LOGS/refresh-$pr.out")
    line=$(grep -E "^(REFRESHED|REGENERATED|RERAN|NEEDS-AGENT|SKIPPED|WORKFLOW-BROKEN|MERGED|CLOSED|QUEUED|DROPPED|WAITING) #?$pr( |\$)" <<<"${out//$'\r'/}" | head -1)
    word=${line%% *}
    detail=${line#"$word $pr"}
    detail=${detail# }
    local base="pr-refresh: ${line:-no answer (see $LOGS/refresh-$pr.log)}"
    NOTE=$base
    # Both SKIPPED and NEEDS-AGENT can report a rejected push. The next normal
    # poll classifies fresh state and can retry or escalate if the problem persists.
    if [[ $detail == *"push rejected (did the branch move?)"* ]]; then
        if [[ $key == unmergeable ]]; then state_put "rejected:$key:$pr:$sha"; fi
        NOTE="$base; checking again on the next poll"
        return 0
    fi
    case $word in
        REFRESHED | REGENERATED | RERAN)
            if [[ $detail == *"re-enqueue failed"* ]]; then
                STATE_WORD=NEEDS-AGENT
                label_pr "$pr" "$mark" "$sha" "pr-refresh.sh ran but could not enqueue it: $detail" "$auto" || { [[ $? != 4 ]] || return 4; }
                NOTE="$base; $NOTE"
            else
                STATE_WORD=REFRESHED
            fi
            ;;
        SKIPPED)
            if [[ $detail == *"re-enqueued"* ]]; then
                STATE_WORD=REFRESHED
            elif [[ $detail == "(in the merge queue)" || $detail == "(merged)" || $detail == "(closed)" ]]; then
                :  # it moved on after the query of this pass: nothing for an agent
            elif [[ $detail == *"could not"* ]]; then
                :  # tried again after a while, a few times
            else
                STATE_WORD=NEEDS-AGENT
                label_pr "$pr" "$mark" "$sha" "pr-refresh.sh skipped it: $detail" "$auto" || { [[ $? != 4 ]] || return 4; }
                NOTE="$base; $NOTE"
            fi
            ;;
        QUEUED)
            if [[ $key == unmergeable && $detail == *"no conflict with main"* ]]; then
                STATE_WORD=NEEDS-AGENT
                label_pr "$pr" unmergeable "$sha" "$why and it merges cleanly with main: the queue cannot build it with the entries ahead of it" "$auto" || { [[ $? != 4 ]] || return 4; }
                NOTE="$base; $NOTE"
            fi
            ;;
        NEEDS-AGENT | WORKFLOW-BROKEN)
            STATE_WORD=NEEDS-AGENT
            if [[ $key == red ]]; then
                label_pr "$pr" red "$sha" "a required check failed: $why; pr-refresh.sh: $detail" "$auto" || { [[ $? != 4 ]] || return 4; }
            else
                label_pr "$pr" "$mark" "$sha" "pr-refresh.sh could not bring it up to date: $detail" "$auto" || { [[ $? != 4 ]] || return 4; }
            fi
            NOTE="$base; $NOTE"
            ;;
        *) ;;  # nothing it could do now: tried again after a while
    esac
}

# resume_refreshes — the refreshes a killed loop left: one still running is waited
# for, one that answered is acted on, and one that died without an answer is run
# again by the next pass, its try not counted.
resume_refreshes() {
    local mode=$1 marker pr kind sha why auto started child key STATE_WORD NOTE
    for marker in "$DIR"/refreshing/*; do
        [[ -f $marker ]] || continue
        pr=${marker##*/} kind='' sha='' why='' auto='' started='' child=''
        { read -r kind; read -r sha; read -r why; read -r auto; read -r started; read -r child; } <"$marker"
        if alive "$child" pr-shepherd || alive "$child" "${REFRESH##*/}"; then
            echo "$pr RESUMING waiting for the refresh a stopped loop left running"
            while alive "$child" pr-shepherd || alive "$child" "${REFRESH##*/}"; do sleep 1; done
        fi
        key=${kind%%:*}
        if [[ -s $LOGS/refresh-$pr.out && $started =~ ^[0-9]+$ ]] && (($(now) - started < RESUME_MAX_AGE)); then
            [[ $mode != wait ]] || continue
            if [[ ${current_heads[$pr]-} == "$sha" ]]; then
                STATE_WORD=RESUMED NOTE=''
                resumed[$pr]=1
                apply_refresh "$pr" "$kind" "$sha" "$why" "$auto" || { [[ $? != 4 ]] || return 4; }
                echo "$pr $STATE_WORD (the refresh of a stopped loop); $NOTE"
            fi
        elif [[ -n $key ]]; then
            state_put "resume:$key:$pr:$sha${kind#"$key"}"
            echo "$pr RESUMING the refresh a stopped loop did not finish is run again"
        fi
        rm -f "$marker"
    done
}

# ---- one pass ---------------------------------------------------------------------

# lookup <PR>... — one query for the --wake-on-merge pull requests that are not in
# the open list. Prints "<number> <MERGED|CLOSED|OPEN|NOTFOUND>" lines; returns
# like pass. A number GitHub does not know comes as null with a NOT_FOUND error
# beside the others' data (and gh fails): that alone is not a failed read.
lookup() {
    local owner=${REPO%/*} name=${REPO#*/} number fields='' failed=0
    for number; do fields+=" p$number: pullRequest(number: $number) { state closedAt }"; done
    # shellcheck disable=SC2016  # $owner and $name are GraphQL variables, not shell ones
    local query='query($owner: String!, $name: String!) { repository(owner: $owner, name: $name) {'
    gh api graphql -F owner="$owner" -F name="$name" -f query="$query$fields } }" >"$JSON" 2>"$ERR" </dev/null || failed=1
    "$PYTHON" -I - "$JSON" "$failed" "$@" 2>>"$ERR" <<'PY' && return 0
import json, sys
from datetime import datetime

path, failed, numbers = sys.argv[1], sys.argv[2] == '1', sys.argv[3:]
sys.stdout.reconfigure(newline='\n')
try:
    with open(path, encoding='utf-8') as f:
        data = json.load(f)
    errors = data.get('errors') or []
    if any(e.get('type') != 'NOT_FOUND' for e in errors) or (failed and not errors):
        sys.exit(json.dumps(errors))
    found = data['data']['repository']
    lines = []
    for n in numbers:
        pr = found['p' + n]
        closed = pr.get('closedAt') if pr else None
        when = int(datetime.fromisoformat(closed.replace('Z', '+00:00')).timestamp()) if closed else 0
        lines.append((n, pr['state'] if pr else 'NOTFOUND', when))
except (OSError, ValueError, KeyError, TypeError, AttributeError):
    sys.exit('the answer holds no pull request states')
for line in lines:
    print(*line)
PY
    rate_limited "$ERR" "$JSON" && return 4
    return 1
}

# pass — reads, decides, acts and prints. 0 when it ran; 1 when GitHub could not
# be read (ERR holds why); 4 on a rate limit. Fills WOKEN, MERGED_LIST and
# CLOSED_LIST.
pass() {
    WOKEN=() MERGED_LIST=() CLOSED_LIST=()
    local owner=${REPO%/*} name=${REPO#*/}
    # shellcheck disable=SC2016  # $owner and $name are GraphQL variables, not shell ones
    gh api graphql --paginate --slurp -F owner="$owner" -F name="$name" -f query='
        query($owner: String!, $name: String!, $endCursor: String) {
          repository(owner: $owner, name: $name) {
            pullRequests(states: OPEN, first: 50, after: $endCursor, orderBy: {field: CREATED_AT, direction: DESC}) {
              pageInfo { hasNextPage endCursor }
              nodes {
                number title body headRefOid isDraft mergeable mergeStateStatus updatedAt
                files(first: 100) { pageInfo { hasNextPage } nodes { path changeType } }
                builderCommits: commits(last: 50) { nodes { commit { message } } }
                labels(first: 30) { nodes { name } }
                autoMergeRequest { enabledAt }
                mergeQueueEntry { state position }
                comments(last: 100) { pageInfo { hasPreviousPage } nodes { body updatedAt } }
                timelineItems(last: 1, itemTypes: [ADDED_TO_MERGE_QUEUE_EVENT, REMOVED_FROM_MERGE_QUEUE_EVENT]) {
                  nodes { __typename ... on RemovedFromMergeQueueEvent { reason createdAt } }
                }
                commits(last: 1) { nodes { commit { oid committedDate pushedDate
                  statusCheckRollup { contexts(first: 100) { pageInfo { hasNextPage } nodes {
                    ... on CheckRun { name status conclusion }
                    ... on StatusContext { context state }
                  } } } } } }
              }
            }
          }
        }' >"$JSON" 2>"$ERR" </dev/null || {
        rate_limited "$ERR" "$JSON" && return 4
        return 1
    }
    local plan code=0 looping=0 named=("${NAMED[@]}")
    if [[ $MODE == loop ]]; then
        looping=1
        read_wake_file
        named+=("${FILE_NAMED[@]}")
    fi
    plan=$(SHEPHERD_LOOP=$looping SHEPHERD_NAMED="${named[*]}" classify "$JSON" "${TARGETS[@]}" 2>"$ERR") || code=$?
    if ((code == 4)); then return 4; elif ((code)); then return 1; fi
    [[ ! -s $ERR ]] || cat "$ERR" >&2
    plan=${plan//$'\r'/}

    local us=$'\x1f' tag number STATE_WORD detail action sha why auto kind line event NOTE

    # The named pull requests that are not in the answer, looked up before anything
    # is written: a failed lookup ends the pass, and a label added by it would
    # never reach WAKE.
    local absent=() found=''
    while IFS=$us read -r tag number STATE_WORD detail action sha why auto; do
        [[ $tag != PR || $auto != named ]] || absent+=("$number")
    done <<<"$plan"
    if ((${#absent[@]})); then
        found=$(lookup "${absent[@]}") || return $?
    fi
    local -A looked=() closed_at=() current_heads=() resumed=()
    local closed
    while read -r number line closed; do
        [[ -n $number ]] || continue
        looked[$number]=$line
        closed_at[$number]=${closed%$'\r'}
    done <<<"$found"

    if [[ $MODE == loop && $DRY_RUN == 0 ]]; then
        while IFS=$us read -r tag number sha; do
            if [[ $tag == LIVE ]]; then current_heads[$number]=$sha; fi
        done <<<"$plan"
        resume_refreshes apply || return $?
    fi

    # A loop says these at once: a refresh below can take a long time.
    if [[ $MODE == loop ]]; then
        for number in "${absent[@]}"; do
            case ${looked[$number]-} in
                MERGED | CLOSED)
                    state_put "over:$number"
                    closed=${closed_at[$number]:-0}
                    # A named PR already over when this watch began is history.
                    if ((closed == 0 || closed >= WATCH_SINCE)) ||
                        grep -q "^track:$number " "$STATE" 2>/dev/null; then
                        emit_once "over:$number" "${looked[$number]}" "$number"
                    fi
                    ;;
                NOTFOUND) event_hourly "missing:$number" GONE "$number" "not found: check the wake-on-merge list" ;;
            esac
        done
    fi

    while IFS=$us read -r tag number STATE_WORD detail action sha why auto; do
        if [[ $tag == REC ]]; then
            state_put "$number"
            # Open again: a later merge or close is a new event.
            [[ $number != open:* ]] || unset "SENT[over:${number#open:}]"
            continue
        fi
        if [[ $tag == HOLD ]]; then
            ((STOP == 0)) || break
            hold_pr "$number" || { [[ $? != 4 ]] || return 4; }
            continue
        fi
        if [[ $tag == RELEASE ]]; then
            ((STOP == 0)) || break
            release_pr "$number" || { [[ $? != 4 ]] || return 4; }
            continue
        fi
        if [[ $tag == UNPROVEN ]]; then
            unproven_pr "$number"
            continue
        fi
        [[ $tag == PR ]] || continue
        [[ -z ${resumed[$number]-} ]] || continue
        ((STOP == 0)) || break
        NOTE=''
        if [[ $auto == named ]]; then
            case ${looked[$number]-} in
                MERGED) STATE_WORD=MERGED detail='(merged)' && MERGED_LIST+=("$number") ;;
                CLOSED) STATE_WORD=CLOSED detail='(closed without merge)' && CLOSED_LIST+=("$number") ;;
                OPEN) STATE_WORD=WAITING detail='(opened during the poll; checking again next pass)' ;;
                *) detail='(not found)' ;;
            esac
        fi
        kind=${action#*:}
        case $action in
            wake:*)
                # Reviewer and agent events are recorded against the head commit.
                state_put "$kind:$number:$sha"
                WOKEN+=("$number ($why)")
                event=WAKE
                [[ $kind != ready ]] || event=READY
                [[ $MODE != loop ]] || emit_once "$kind:$number:$sha" "$event" "$number" "$why"
                ;;
            label:*) label_pr "$number" "$kind" "$sha" "$why" "$auto" || { [[ $? != 4 ]] || return 4; } ;;
            refresh:*) refresh_pr "$number" "$kind" "$sha" "$why" "$auto" || { [[ $? != 4 ]] || return 4; } ;;
        esac
        if [[ $STATE_WORD == HELD ]]; then
            # Once for each head. classify sees to that through the state file,
            # which a dry run does not write: LAST covers a dry --loop.
            if [[ ${LAST[$number]-} != "HELD $sha" ]]; then
                if [[ $MODE == loop ]]; then emit HELD "$number" "$detail"; else echo "HELD $number $detail"; fi
            fi
            LAST[$number]="HELD $sha"
            continue
        fi
        line="$number $STATE_WORD $detail${NOTE:+; $NOTE}"
        # A loop prints a pull request again only when its line changed.
        if [[ $MODE == once || ${LAST[$number]-} != "$line" ]]; then echo "$line"; fi
        LAST[$number]=$line
    done <<<"$plan"
    return 0
}

# ---- main ---------------------------------------------------------------------------

# numbers <number>... — "1,2,3", or "-" for none.
numbers() {
    local IFS=,
    echo "${*:--}"
}

usage() {
    sed -n '2,/^# The GraphQL/p' "${BASH_SOURCE[0]}" | sed '$d' | sed 's/^# \{0,1\}//' >&2
    exit 2
}

# one line for each way the script ends
cleanup() {
    local code=$?
    rm -f "$JSON" "$ERR"
    [[ $LOCKED == 1 ]] || return 0
    if [[ $MODE == loop ]]; then emit STOPPED "(exit $code)"; fi
    rm -f "$DIR/pid"
    printf '.' >&"$GUARD_INPUT"
    wait "$GUARD_PID"
}

main() {
    MODE=once DRY_RUN=0 REPO=$DEFAULT_REPO
    local interval=$MIN_INTERVAL argument stop_first=0 stop_only=0
    DIR=${SHEPHERD_DIR:-} LOCKED=0 STOP=0
    TARGETS=() NAMED=()
    while (($#)); do
        argument=$1
        shift
        case $argument in
            --once) MODE=once ;;
            --loop) MODE=loop ;;
            --restart) MODE=loop stop_first=1 ;;
            --stop) stop_only=1 ;;
            --dir)
                if ! (($#)) || [[ -z $1 ]]; then
                    echo "pr-shepherd: --dir wants a directory" >&2
                    exit 2
                fi
                DIR=$1
                shift
                ;;
            --dry-run) DRY_RUN=1 ;;
            --wake-on-merge)
                if ! (($#)) || ! [[ $1 =~ ^#?[0-9]+(,#?[0-9]+)*$ ]]; then
                    echo "pr-shepherd: --wake-on-merge wants pull request numbers separated by commas" >&2
                    exit 2
                fi
                local list=() number
                IFS=, read -r -a list <<<"$1"
                for number in "${list[@]}"; do NAMED+=("$((10#${number#\#}))"); done
                shift
                ;;
            --interval)
                if ! (($#)) || ! [[ $1 =~ ^[0-9]+$ ]] || (($1 < MIN_INTERVAL)); then
                    echo "pr-shepherd: --interval wants a number of seconds, $MIN_INTERVAL or more" >&2
                    exit 2
                fi
                interval=$1
                shift
                ;;
            --quiet-after)
                if ! (($#)) || ! [[ $1 =~ ^[1-9][0-9]*$ ]]; then
                    echo "pr-shepherd: --quiet-after wants a number of minutes, 1 or more" >&2
                    exit 2
                fi
                QUIET_AFTER=$1
                shift
                ;;
            --repo)
                if ! (($#)) || ! [[ $1 =~ ^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$ ]]; then usage; fi
                REPO=$1
                shift
                ;;
            -h | --help) usage ;;
            -*) usage ;;
            *) [[ ${argument#\#} =~ ^[0-9]+$ ]] || usage; TARGETS+=("${argument#\#}") ;;
        esac
    done

    local default_dir=0
    if [[ -z $DIR ]]; then
        DIR=${TMPDIR:-/tmp}/pr-shepherd-${REPO//\//-}
        default_dir=1
    fi
    if ((stop_only)); then
        stop_loop
        exit 0
    fi

    PYTHON=$(command -v python || command -v python3) || { echo "pr-shepherd: python is not on PATH" >&2; exit 3; }
    command -v gh >/dev/null || { echo "pr-shepherd: gh is not on PATH" >&2; exit 3; }
    PRUNE_GIB=${SHEPHERD_PRUNE_GIB:-30} WAKE_GIB=${SHEPHERD_WAKE_GIB:-10}
    if ! [[ $PRUNE_GIB =~ ^(0|[1-9][0-9]{0,8})$ && $WAKE_GIB =~ ^(0|[1-9][0-9]{0,8})$ ]] ||
        ((WAKE_GIB > PRUNE_GIB)); then
        say "disk thresholds must be whole GiB, with the wake threshold at or below the prune threshold"
        exit 2
    fi
    DISK_ROOT=${SHEPHERD_UMBRELLA:-$SCRIPT_DIR/../..}
    if [[ -z ${SHEPHERD_UMBRELLA:-} && ! -f $DISK_ROOT/tools/prune-worktrees.mjs ]]; then
        DISK_ROOT=$SCRIPT_DIR
        [[ ! -f $PWD/tools/prune-worktrees.mjs ]] || DISK_ROOT=$PWD
    fi
    LOGS=$DIR/logs
    mkdir -p "$LOGS" "$DIR/refreshing" || { echo "pr-shepherd: cannot write $DIR" >&2; exit 3; }
    EVENTS=$DIR/events
    STATE=${SHEPHERD_STATE:-$DIR/state}
    JSON=$(mktemp "$DIR/answer.XXXXXX") || exit 3
    ERR=$(mktemp "$DIR/errors.XXXXXX") || { rm -f "$JSON"; exit 3; }
    declare -gA LAST=() SENT=()
    trap cleanup EXIT
    trap 'STOP=1' INT TERM
    if [[ $DRY_RUN == 0 ]]; then
        ((!stop_first)) || stop_loop
        take_dir
    fi
    # The state file of the loop that exited on each wake: carried over once.
    local old=${TMPDIR:-/tmp}/pr-shepherd-state-${REPO//\//-}
    if ((default_dir && !DRY_RUN)) && [[ -z ${SHEPHERD_STATE:-} && ! -e $STATE && -f $old ]]; then
        cp "$old" "$STATE"
    fi
    if [[ $MODE == loop && $DRY_RUN == 0 ]]; then
        touch "$EVENTS" || exit 3
        say "events: $EVENTS ; pull requests to report: $DIR/wake-on-merge"
        wait_for_prune
        resume_refreshes wait
    fi

    WATCH_SINCE=$(now)
    if [[ $MODE == loop ]]; then
        local started
        started=$(awk '$1 == "watch:since" { print $2; exit }' "$STATE" 2>/dev/null)
        if [[ $started =~ ^[0-9]+$ ]]; then
            WATCH_SINCE=$started
        else
            state_put_at watch:since "$WATCH_SINCE"
        fi
    fi

    local code failures=0 outage=0 read_state
    if [[ $MODE == loop ]]; then
        read_state=$(awk '$1 == "watch:read-error" || $1 == "watch:read-ok" { last = $1 } END { print last }' "$STATE" 2>/dev/null)
        [[ $read_state != watch:read-error ]] || outage=1
    fi
    while ((STOP == 0)); do
        state_prune
        code=0
        check_disk || code=$?
        ((STOP == 0)) || break
        if ((code == 0)); then
            pass
            code=$?
        fi
        if ((code == 0)); then
            failures=0
            if ((outage)); then
                state_put watch:read-ok
                emit OK "the pull requests are read again"
                outage=0
            fi
            if [[ $MODE == loop ]]; then
                nap "$interval"
                continue
            fi
            if ((${#MERGED_LIST[@]} + ${#CLOSED_LIST[@]})); then
                echo "DONE merged=$(numbers "${MERGED_LIST[@]}") closed=$(numbers "${CLOSED_LIST[@]}")"
                ((${#WOKEN[@]} == 0)) || echo "WAKE ${WOKEN[*]}"
            elif ((${#WOKEN[@]})); then
                echo "WAKE ${WOKEN[*]}"
            else
                echo QUIET
            fi
            exit 0
        fi
        if ((code == 4)); then
            if [[ $MODE == loop ]]; then
                event_hourly rate ERROR "GitHub rate limit; stopping the shepherd"
            fi
            say "GitHub rate limit; stopping the shepherd"
            exit 3
        fi
        failures=$((failures + 1))
        say "could not read the pull requests ($failures): $(head -c 300 "$ERR" | tr '\n' ' ')"
        [[ $MODE == loop ]] || exit 3
        if ((failures >= 3 && !outage)); then
            state_put watch:read-error
            emit ERROR "could not read the pull requests $failures times; still trying: $(head -c 200 "$ERR" | tr '\n' ' ')"
            outage=1
        fi
        nap "$interval"
    done
    exit 130
}

# Sourced (to try one function), it only defines.
[[ ${BASH_SOURCE[0]} != "$0" ]] || main "$@"
