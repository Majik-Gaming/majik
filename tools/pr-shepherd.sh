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
#                 the refresh it is running first. Only the process whose lock
#                 guard holds DIR/lock is signalled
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
# A draft is its builder's (majik.project#203): never refreshed, labelled or
# commented on, red or not (but for the refresh of a conflicted one, below).
# Failed required checks (#6369, #6394): drafts, held pull requests and pull
# requests outside the active watch get RED once per head. An approved head whose
# NOT-ENQUEUED line names the failed checks gets that line only.
# The event names failed CI jobs or dco on the current head when every check on the
# head has finished, build-test and dco among them, or on the first poll at least
# 10 minutes after the first of those failures completed (GitHub's completedAt).
# "needs-agent" suppresses the event. Only the latest CI run counts.
# An old build-test does not count while a job is re-run or when
# that job finished after it. A failure a re-run clears in time is not said, and
# one still red is timed from the new failure. A cancelled check or workflow
# does not count (but for a leg its time limit ended, which is named), nor does a
# check that is not required; client-contract is
# named beside a required failure, and alone keeps its own wake (below). A new push
# re-arms it. The event uses the open-list read and writes nothing to GitHub; for a
# cancelled leg (or a failed guards leg) it reads that job's annotations and, when
# they name a time limit, its log, once for each head.
# A completed PR job with a lost runner is retried once per head and job, using
# the run's latest jobs and the failed job's log. A timeout or failed test does
# not count as a lost runner. While GitHub still shows the old attempt, the
# watcher waits for the retry to report; it keeps any approval of the head. A
# retry that has not finished after an hour is said (NEEDS-AGENT), and from then
# on, as after a second loss or a retry GitHub did not confirm, the red is said
# like any other. A run whose jobs or logs cannot be read is tried three times.
# When at most three checks are unfinished, HUNG names any still running past
# their job limits, once per attempt (356702757). Uses the same open-list read,
# including on drafts and held heads. The queue tests a different commit.
# A green draft (every check on the head concluded as
# success, neutral or skipped, build-test and dco among them) that GitHub reports
# as mergeable with main gets READY once per head commit, unless it has the label
# "needs-agent" (an agent has it) or a review is live; the label "hold" does
# not hide a draft (it still gets READY, though "hold" stops its conflict refresh).
# Returning a pull request to draft ends its earlier review (#6214). The next
# green head is READY like any other draft, including after a hold or an approval
# for an older head. The poll reads the newest conversion to draft with the open
# list (no extra call).
# When required checks passed on the current head but it conflicts with main,
# WAKE asks its builder to refresh on the first such pass, once per head (majik.project#214).
# When only client-contract is red the session is woken to read its log. Every open
# draft is read; none has to be named. The shepherd never marks one ready.
#
# A builder at work. A builder opens its draft early with "<!-- builder:working -->"
# in the first line of its text and takes the line out when it is done (the test of
# tools/orchestrator/start-review.sh in the umbrella). A draft with the line gets
# no READY, RED or DRAFT-RED line (the quiet wake of a red draft included) and
# nothing is recorded as said: the first pass without it reports the head as above,
# also the one that was held back, and only then does a red draft's quiet time
# start. HUNG, the refresh of a conflicted draft and its lines, "needs-agent" and
# "hold" are as for any draft. A builder that died leaves the line in: three hours
# after the head commit one WAKE says so, once for each head. Out of draft the line
# means nothing.
#
# Reviewers (majik.project#204). The shepherd writes no label and no comment of its
# own: holding a pull request is the session's and the reviewer's act. The session
# labels "hold" when it marks a pull request ready and starts a reviewer; the
# reviewer removes it when it enqueues, or the shepherd does, in the one case of an
# approved head below. A reviewer's first comment
# begins with "<!-- review:start -->". An open pull request out of draft that is
# green and mergeable with main, past the grace period, has no review started,
# no "hold", no auto-merge, no queue entry and no queue event, gets READY once per head
# commit. READY names the first matching route from tools/review-routes.txt
# and the builder's provider (the body's "Built by:" line, or unknown).
# Only a head about to get READY can trigger file pagination. The watcher
# checks the number of paths against GitHub's total and can use a pinned
# local diff if the API list is incomplete. If the list is still incomplete,
# the rules are unreadable, or a rename is uncertain, it routes to the architect.
# A complete list with no match routes to the reviewer.
# If the comment history is longer than the poll reads
# and holds no review start, the answer is WAITING (an event WAKE): check the older
# comments for a review start before assigning a reviewer. When the oldest comment
# read predates the last conversion to draft, older ones cannot hold a live start.
# "Once for each head" lives in the state file. A lost state file can repeat one
# READY for a head the session has not answered yet (a draft; a pull request out
# of draft that has neither "hold" nor a review start); it never makes the shepherd
# write to GitHub, and a head with a review start, or a pull request out of draft
# with "hold", is never repeated.
#
# Approved heads (majik.project#220). After an unedited review start from the same
# account, the reviewer records approval in an unedited comment whose first line is
#   <!-- review:approved <the full 40-hex sha of the head> -->
# posted by an OWNER, MEMBER or COLLABORATOR (the repository is public). The poll
# reads the last 100 comments, labels, target and timeline together. Only the engine
# main queue is eligible, never forks. A pull request out of draft that has
# no auto-merge, no queue entry and no needs-agent, whose approval names exactly
# its current head (a later push makes the comment name another head and cancels it),
# newer than a removal, force push, restore, reopen, base change or ready event and
# than the last time "hold" was put on (a hold put on later is a stop), whose
# checks are all green (including client-contract) and that GitHub reports
# MERGEABLE, gets ENQUEUED: "gh pr merge <N> --squash --auto --match-head-commit
# <sha>", the queue's own call and the engine's only merge path, then the label
# "hold" is removed if it is on (never in any other case). Once per head ("enqueued:"
# in the state file); a failed call is tried again after 5 minutes, 3 times in all,
# then said once. Running checks and unknown mergeability are waits, not decisions.
# NOT-ENQUEUED says why not, once per head and reason, and leaves "hold" as it is: a
# draft; the approval names another head (a push followed it); checks failed (named);
# conflicts with main; labelled needs-agent; hold put on after the approval; the
# approval predates a queue removal; it left the queue (said for each removal); or
# three failed calls. Approved heads are handled first in a pass. A dry run decides
# and prints and writes nothing.
#
# One later head keeps the approval (355385579): the merge workflow's own table
# merge of main (.github/workflows/merge-rows.yml). All of this, else it is
# NOT-ENQUEUED as any other push:
#   - GitHub reports github-actions[bot] as author and committer of the head (an
#     extra condition only: both can be forged);
#   - tools/pr-shepherd-carry.py proves the content: the head has two parents, the
#     approved head first and a commit of main second; merging them again, from
#     objects fetched then, with this checkout's row driver and main's attributes,
#     gives the head's tree; git could not merge only row tables; no row of a table
#     and no family's catalog facts changed on both sides; and the main it brought in changes no
#     .gitattributes, row driver, table list, merge-rows workflow or script,
#     pr-refresh.sh or pr-shepherd*;
#   - no review started since the approval (edited or not), and since it no force
#     push, restore, reopen, base change, ready event or queue removal, but for one
#     removal for "merge_conflict" older than the head commit.
# One merge only: a second one has another first parent than the approved head and
# needs a new review (GitHub's account is read for the head alone, and one level
# keeps the proof against what a reviewer saw). Everything else an enqueue needs
# stays, on the new head. One comment, written before the merge call, names both
# heads and main's commit; it is no approval record. ENQUEUED says it too.
#
# One removal is answered with a second enqueue of the same approved head: the
# queue removed it for failed checks or a timeout, and every job of its queue run
# that failed or was cancelled (build-test aside) ended at its time limit, by its
# annotation, with a log that was read and names no failed or unfinished test.
# Once per head, within 6 hours of the removal, with everything else an enqueue
# needs, and an ENQUEUED event. A second removal of the head, a failed test,
# another head or a run that cannot be read is NOT-ENQUEUED, never tried again
# ("dropped:" and "requeued:" in the state file). The run, its jobs and their
# annotations and logs are read only for such a removal.
#
# A pull request is watched when it is open, not a draft, and has auto-merge on,
# a merge queue entry or the label "shepherd" (put the label on a pull request
# that has auto-merge off but should be watched), or the queue dropped it in the
# last 6 hours (a drop clears auto-merge). The label "needs-agent" takes a pull
# request out of the watch: an agent has it; remove the label when it is done.
# "hold" leaves refreshes and triage to the holder, even on a named pull request
# (a held draft is never refreshed by the watcher).
#
# A draft that conflicts with main (#6178): once its head has stood 180 s (from the
# first pass that saw it) the watcher prepares a merge of main with
# pr-refresh.sh --prepare, one at a time and one start for each pass, and publishes
# it on a later pass with --publish after reading the pull request again (same head,
# still a draft, no hold, no review, no auto-merge or queue entry). The main merged
# is the tip of main, read by the open-list query, never baseRefOid, which GitHub
# leaves at the pull request's last update (#6407); --publish checks a candidate
# whose main has moved since, and any other result for an old main is made again. It
# never refreshes one that is from a fork, not based on main, has a live review
# (a trusted review:start newer than the newest conversion to draft), whose labels
# or older comments were not all read, or whose branch name is odd; its builder is
# told once (WAKE). A real source conflict, or a regeneration it cannot finish,
# wakes the builder once for each head, naming the files; after that, or after a
# refresh, nothing more is said of that head. Nothing is labelled, commented or marked
# ready. A stop waits for the preparation that runs; the next loop finishes it.
#
# An agent may stop without a word (#5851), so either label is timed for every open
# pull request but a draft and one the merge queue can still merge, whether or not
# it is watched otherwise. So is a red or conflicted draft without "needs-agent"
# ("red draft") unless the current conflict or client contract has its own wake.
# Its builder may have stopped. The time runs from the first pass that saw the label
# on the head commit, or from the last
# comment written or edited since. When it reaches --quiet-after the pass prints
# "<number> NEEDS-AGENT <label>, no activity for <m> min" and wakes, once for
# each head commit. Only commits and comments count: an agent that is running tests
# looks quiet, so the wake asks for a check, not for a replacement. A hold whose
# holder's reviewer started a review since the hold went on waits 120 minutes
# (a review takes that long), not --quiet-after; a due wake is said on the next
# pass if nothing happened in between. A hold with an approval of the current
# head instead wakes once after 12 hours, with "hold, approved head <head> still
# waiting to land after <m> min".
#
# Pull request lines on stdout: <number> <STATE> <detail>, except HELD below.
#   MERGING     in the merge queue (read from the queue entry: GitHub clears the
#               auto-merge flag when it queues a pull request)
#   WAITING     checks running, or within the grace period of a push (90 s), or
#               left the queue less than a minute ago
#   OK          every check is green and nothing is wanted of it
#   RED         a required check failed (CI job or dco). Drafts, held pull requests
#               and those outside the active watch get the read-only event above. A watched
#               pull request with a failed check keeps auto-merge on and never queues. Runs
#               pr-refresh.sh --rerun-flaky once (re-runs a known flaky failure,
#               rebuilds drifted tables, merges main); what it cannot fix gets
#               the label and ONE comment naming the failed checks, once for each
#               head commit
#   CONFLICT    conflicts with main, so GitHub starts no CI run: pr-refresh.sh
#   HELD <number> conflicts with main; the holder refreshes (head <sha7>, notify its
#               reviewer now) (once per head)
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
#   ENQUEUED    an approved head went green and mergeable: gh pr merge --squash
#               --auto --match-head-commit, then "hold" removed if it was on
#   NOT-ENQUEUED an approval exists but the head was not enqueued (reason in the line)
#   DRAFT-CONFLICT  draft conflicts with main: the watcher refreshes it once its
#               head has stood 180 s, or says why it does not
#   DRAFT-RED   a draft is green but for client-contract
#   HUNG        a check is still running past its job limit (above)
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
# error it cannot get past (a query that keeps failing, a GitHub refusal: --once
# does not wait for one, it says when the next read is allowed).
#
# The loop and its events (#5975). One writer per repository and state directory. Each event is
# one line, "<UTC time> <KIND> ...", appended to DIR/events as it happens (and
# printed). At 1 MiB events rotates to events.1:
#   WAKE <number> <reason>   labelled needs-agent now, its agent went quiet, a draft
#                            conflicts with main in a way the watcher does not
#                            refresh (why, with the head and its builder), a
#                            draft refresh failed or could not be pushed three
#                            times, a held head changed that no live review or
#                            approval covers (live: a review start with no later
#                            comment, for at most the review quiet time),
#                            a draft has a red client contract with other checks green,
#                            or its text still says that the builder is at work
#   RED <number> <failed jobs> (<short head>); built by <provider>[; time limit, no test failed: <legs>]
#                            a required check failed; once for each head. A leg a
#                            time limit ended (GitHub's annotation on it, no failed
#                            test in its log) is named as such, not as a test failure.
#                            With a failed test in that log it is "a test failed
#                            before the time limit"; with a log that cannot be read,
#                            "time limit, log not read"
#   HUNG <number> <check> running <n> min (<sha7>)
#   REFRESH <number> <what>  information only: a conflicted draft is pending, was
#                            refreshed (head -> new head, waiting for CI), or the
#                            refresh was refused or discarded, and why. The first
#                            refresh published says so: watch it, record it on
#                            Majik-Gaming/majik#6178
#   READY <number> <detail>  green and waiting for a reviewer; the detail names the
#                            route and the builder's provider
#   RERUN <number> <job> lost its machine
#                            a failed Actions job was restarted. A second loss,
#                            an unconfirmed retry or one not finished after an
#                            hour gives WAKE <number> NEEDS-AGENT with the job
#                            and reason, once
#   ENQUEUED <number> ...    the approved head was enqueued (and "hold" removed)
#   NOT-ENQUEUED <number> .. an approved pull request was not enqueued, and why;
#                            once for each head and reason
#   MERGED <number>          a tracked pull request was merged ...
#   CLOSED <number>          ... or closed; said once
#   HELD <number> ...        a held pull request conflicts with main; once per head
#   GONE <number> ...        a --wake-on-merge number GitHub does not know
#   ERROR <what>             GitHub cannot be read, or a bad line in the list;
#                            refusals that go on after the waits end the loop with exit 3
#   PAUSED GitHub refused <resource> (<hourly quota used up|short refusal>); next read at <UTC time>
#                            GitHub refused a call (a rate limit); the loop waits for the
#                            time GitHub stated and goes on. Once for a pause (#6170)
#   RESUMED reads work again after <m> min
#                            the first read that worked after a PAUSED; once
#   OK <what>                it can be read again
#   DISK <what>              free space is still low after the prune check
#   COMMANDER-REFRESH <what> a refresh of the status page's Commander figures failed or
#                            could not start, has had no success for over a day (said
#                            once the loop has seen that for 2 hours), or needs a
#                            person; and "cleared" once it succeeds. From its local
#                            health file
#   SCHEDULED-RED <workflow> <run url>[ (...)]
#                            the latest completed scheduled run of a workflow on main
#                            failed; said once, also across restarts (not again while it
#                            stays red). "(GitHub could not be read: re-run it, no item)"
#                            when that is all that failed it, "(log not read)" when the
#                            run's log could not be read. A workflow with the line
#                            "# pr-shepherd: say every red run" (bot-play.yml) is said
#                            again for each newer red run. The slow-leg report
#                            names each newly slow job, even while it stays red,
#                            with elapsed time, limit and share
#   SCHEDULED-OK <workflow> <run url>
#                            a newer scheduled run, or one started by hand on main,
#                            passed; once
#   SCHEDULED-RED <repository> <workflow> <run url>[ (...)]
#   SCHEDULED-OK <repository> <workflow> <run url>
#                            the same for a scheduled workflow of the client
#                            (Majik-Gaming/majik.client); one that stays red is said once
#   STOPPED (exit <n>)       the loop ended
# The scheduled workflows are those of .github/workflows beside this script whose "on:"
# holds "schedule". One with the line "# pr-shepherd: say its runs after CI"
# (ci-slow-legs.yml) has the runs GitHub starts after CI read too, by one more REST
# call at most every 30 minutes, and they count as its scheduled runs. A loop (not --once, not --dry-run) on the default repository reads
# for all of them with at most one REST call in 15 minutes (tools/pr-shepherd-scheduled.py:
# the scheduled runs; the runs started by hand, while something is red; and the log
# that confirms a failure), so a red is said up to 45 minutes after the run ends.
# While the slow-leg report stays red, its newest log is read by one more call at
# most once an hour. The
# record is DIR/scheduled.json.
# The same loop reads the client's scheduled runs (it has no checkout of the client, so
# every workflow with a completed scheduled run there counts), with at most one REST
# call in 30 minutes; a red is said up to 90 minutes after the run ends, later when
# several are red at once. The record is DIR/scheduled-client.json.
# A loop on the default repository, on a machine with the private deck fixtures
# (MAJIK_COMMANDER_FIXTURES, default ~/.majik/commander-fixtures), also starts
# status-page/refresh-commander.mjs --after-merge when the head of main it reads has
# moved. Detached: it is not waited for, and it queues behind one that runs.
# A session starts `tools/pr-shepherd.sh --loop` in the background once and
# follows the file (`tail -n 0 -F DIR/events`). Agents never poll GitHub.
#
# Tracked pull requests: DIR/wake-on-merge (numbers, separated by spaces, commas
# or lines; "# " starts a comment) and --wake-on-merge, which are also watched as
# above; and every pull request a pass has seen labelled "hold", which is only
# reported when it is merged or closed (it stays tracked after the label goes).
# Edit the file at any time; no restart is needed.
#
# Stopping: --stop, --restart, SIGTERM and SIGINT wait for the running
# pr-refresh.sh (and prune), act on its answer and then end the loop (exit 130). A loop that
# was killed outright leaves a marker: the next one waits for that refresh if it
# still runs, and otherwise runs it again at once, the lost try not counted.
# Exit 2 on a bad command line, 3 on refusals that go on after the waits (or one, with
# --once), a missing tool or a loop whose lock guard has ended, 4 when a writer already runs on DIR, or when --stop or
# --restart cannot verify which process that is.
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
# every 90 seconds. A refusal is a pause, not a stop (#6170): the loop waits for the
# time GitHub states in the refused response (retry-after, or x-ratelimit-reset
# against that response's own Date header, never the local clock; 60 s doubling to
# 900 s when GitHub states none; at most 3660 s), respecting the minimum poll
# interval even for a shorter wait. It writes one PAUSED event, reads
# again, and writes one RESUMED after the first read that works. It stops (ERROR,
# exit 3) only when refusals go on after 3 full stated waits, or 6 in a row with no
# stated time. A restart during a pause waits out the rest of it. What counts as a
# refusal is read from the response, never searched for in pull request text: an
# error of type RATE_LIMIT or code graphql_rate_limit, a message that starts "API
# rate limit exceeded", or (for a failed call) status 403 or 429 with retry-after or
# x-ratelimit-remaining 0, or a line of gh's own output that starts "gh:" or
# "GraphQL:" and says so. The headers of each refusal go to DIR/logs/rate-limit.log
# (#6170: the cause is inferred, not proven). The second write of a two-write action
# (the removal of "hold" after an enqueue, the comment after a label) is kept in
# DIR/owed until it is written, and is dropped when the pull request is closed, has
# another head, changed labels, history or review, already has the comment,
# or the record is older than six hours.
# A rejected refresh push is rechecked on the next pass before escalation. A pull
# request the refresh had taken out of the merge queue is labelled on that pass if
# it conflicts, else when it is still not queued 20 minutes after the last push.
# Labels and comments go through the REST API, one write a second at most.
#
# Files in DIR: events, wake-on-merge, state, pid (the running loop), refreshing/
# (the marker of a running refresh), drafting/ (one marker for each draft preparation
# that runs: job, head, branch, main, start, child pid), jobs/ (their folders, for
# pr-refresh.sh), pruning (of a running prune), owed/ (writes a refusal left half
# done), scheduled.json and scheduled-client.json (the scheduled runs) and logs/ (with rate-limit.log).
#
# It never merges around the queue, closes or force-pushes a pull request, and never enqueues one
# that has no recorded approval of its current head (above); only pr-refresh.sh
# pushes, enqueues or dequeues otherwise, by its own rules. It records
# what it did in DIR/state: a pull request is reported once
# for each head commit, and a comment carries a hidden marker
# <!-- pr-shepherd:<kind>:<head sha> --> that is looked for in the comments read.
# The quiet timer is in the same file: needs:<pr>:<sha> is when either agent label
# was first seen, cleared:<pr>:<sha> that both were seen gone, quiet:<pr>:<sha> that
# the wake was given. The wake and held conflict records survive restarts. track:<pr>
# (seen held), over:<pr> (reported merged or closed), open:<pr> (seen open
# again), ready:<pr>:<sha>, contract:<pr>:<sha>, draft-red:<pr>:<sha> and draft-conflict:<pr>:<sha>
# (reported), still-working:<pr>:<sha> (a builder's line left in, said once),
# watch:limit-since, watch:limit-until and watch:limit-over (a pause: when it
# began, when the next read is allowed, when reads worked again), review-started:<pr>
# (the review comment's creation time), reviewed:<pr> (legacy observation time), enqueued:<pr>:<sha>
# and approval-note:<reason>:<pr>:<sha> (an approved head enqueued, or said not to be),
# carried:<pr>:<sha> (the comment on a carried approval is written)
# are kept for good, as are hseen:<pr>:<sha> (the first pass that saw a draft's head, from which
# its 180 s run), dpend, draft-published:<pr>:<sha>, draft-wake, draft-excluded (said once)
# and hhead, hclear, held-head (the head of a held pull request). dtry, dresume and dlost
# (preparations made, interrupted, lost) and dpub, dpubr (pushes made, given back) age out;
# try:approve:<pr>:<sha> counts the failed merge calls; resume:<kind>:<pr>:<sha> takes back a try. A lost state file repeats
# at most one READY for a head nobody has answered (see the Reviewers paragraph).
# Tests: tools/pr-shepherd.tests.sh (SHEPHERD_NOW, SHEPHERD_STATE, SHEPHERD_REFRESH,
# SHEPHERD_SLEEP, SHEPHERD_ROUTES, SHEPHERD_WORKFLOWS and SHEPHERD_CLIENT_REPO stand in
# for the clock, the state file, pr-refresh.sh, sleep, the routes, the workflows'
# folder and the client's repository; empty: the client is not read).
set -uo pipefail

SCRIPT_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)

DEFAULT_REPO=Majik-Gaming/majik
# Its scheduled runs are read too. Set empty (a test) they are not.
CLIENT_REPO=${SHEPHERD_CLIENT_REPO-Majik-Gaming/majik.client}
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
QUOTA_LOW=1000        # GraphQL points left (of 5,000 an hour) under which QUOTA is said
KEEP_STATE=259200
DISK_EVERY=3600      # a prune, and a DISK wake, at most this often
COMMANDER_STALE=86400 # a timed Commander refresh with no success for longer is reported,
COMMANDER_GRACE=7200  # once the loop has seen it so this long: time for a run after a sleep
COMMANDER_GAP=1800    # a longer gap between two looks (the PC slept or was off) starts that again
KEEP_QUIET=2592000   # first-seen and cleared timestamps for quiet timers
EVENT_BYTES=1048576  # rotate at 1 MiB and keep one previous file
QUIET_AFTER=45       # minutes without a commit or comment before an agent's pull request wakes
RED_AFTER=600        # a failed required check of a draft is said this long after it, checks running or not
REVIEW_QUIET=120     # minutes before the pull request of a started review wakes (the observed reviews take 40 to 100)
DRAFT_QUIET=180      # seconds a draft's head stays as it is before the watcher refreshes it
DRAFT_TRIES=3        # prepares (or publishes) before its builder is told (lost preparations: per head)
DRAFT_TIMEOUT=${SHEPHERD_DRAFT_TIMEOUT:-2700} # wall-clock seconds, including builds and slot waits
DRAFT_PUBLISH_TIMEOUT=120 # a stalled Git transport must release the writer
RESUME_MAX_AGE=3600  # the answer of a killed loop's refresh older than this is not acted on
NEEDS_LABEL=needs-agent
HOLD_LABEL=hold   # a person's or agent's: only removed after enqueue
WATCH_LABEL=shepherd
REVIEW_MARKER='<!-- review:start -->'   # the first comment of a reviewer
# The checks that decide whether CI ran: the jobs of ci.yml (the sharded ones
# carry a suffix) and the aggregate build-test. dco is the other required check.
# tools/pr-shepherd.tests.sh checks this against ci.yml.
CI_JOBS='plan|script-suites|windows-slots|core-tests|api-tests|bot-server-gate|full-game-gate|main-caches|build-test'

REFRESH=${SHEPHERD_REFRESH:-$SCRIPT_DIR/pr-refresh.sh}
ROUTES=${SHEPHERD_ROUTES:-$SCRIPT_DIR/review-routes.txt}
SLEEP=${SHEPHERD_SLEEP:-sleep}
WORKFLOWS=${SHEPHERD_WORKFLOWS:-$SCRIPT_DIR/../.github/workflows}
SCHEDULED=$SCRIPT_DIR/pr-shepherd-scheduled.py
CARRY=$SCRIPT_DIR/pr-shepherd-carry.py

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
    if mode == "probe":
        sys.exit(0)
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
        refused prune github 0 - - "$logfile" && return 4
    fi
    return 0
}

check_disk() {
    # With both thresholds disabled there is no disk action to take.
    ((PRUNE_GIB || WAKE_GIB)) || return 0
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

# ---- the Commander refresh ------------------------------------------------------

# start_commander — runs the refresh when main's head moved. The open-list read holds
# that head, so this sees every merge, tracked or not, without another call. The
# refresh decides whether the merge can change a count. It is detached: a
# measurement takes minutes and no pass waits for it.
start_commander() {
    [[ $MODE == loop && $DRY_RUN == 0 && $REPO == "$DEFAULT_REPO" && -n $MAIN_OID ]] || return 0
    local seen='' fixtures=${MAJIK_COMMANDER_FIXTURES:-$HOME/.majik/commander-fixtures}
    local script=$SCRIPT_DIR/status-page/refresh-commander.mjs
    local command=(node "$script")
    [[ -d $fixtures ]] || return 0
    [[ ! -f $DIR/commander-main ]] || read -r seen <"$DIR/commander-main"
    [[ $seen != "$MAIN_OID" ]] || return 0
    echo "$MAIN_OID" >"$DIR/commander-main" || return 0
    [[ -z ${SHEPHERD_COMMANDER:-} ]] || command=("$SHEPHERD_COMMANDER") script=$SHEPHERD_COMMANDER
    if [[ -f $script ]] && command -v "${command[0]}" >/dev/null; then
        "${command[@]}" --after-merge --fixtures "$fixtures" </dev/null >/dev/null 2>&1 &
        disown "$!"
    else
        emit COMMANDER-REFRESH "could not start a refresh after a merge" || true
    fi
}

# The refresh's health file (tools/status-page/refresh-commander.mjs) is local: no
# GitHub call, and the event holds fixed text only. One event when a run fails, stops
# succeeding or needs a person, one when that is over; the state file keeps what was
# last said, so a restart does not repeat it. No file: nothing is known.

# commander_waited — whether the loop has seen the run overdue for long enough. A PC
# that wakes after a day finds it overdue before the timer has had its turn.
commander_waited() {
    local at due looked
    at=$(now) due=$(state_last commander-due) looked=$(state_last commander-look)
    if ((due == 0 || at < due || at - looked > COMMANDER_GAP)); then
        due=$at
        state_put commander-due
    fi
    state_put commander-look
    ((at - due >= COMMANDER_GRACE))
}

check_commander() {
    local file=${MAJIK_COMMANDER_STATE:-$HOME/.majik/commander-refresh}/health
    local is=ok was succeeded='' person='' failed='' key value text
    if [[ -f $file ]]; then
        while read -r key value; do
            value=${value%$'\r'}
            case $key in
                succeeded) succeeded=$value ;;
                person) person=$value ;;
                failed) failed=$value ;;
            esac
        done 2>/dev/null <"$file"
        [[ $succeeded =~ ^[1-9][0-9]{0,11}$ && $person =~ ^[01]$ ]] || return 0 # half written
        ((succeeded - $(now) <= 3600)) || return 0 # the clock went back: nothing is known
        if (($(now) - succeeded > COMMANDER_STALE)); then
            is=stale
        elif [[ $failed == 1 ]]; then
            is=failed
        elif [[ $person == 1 ]]; then
            is=person
        fi
    fi
    was=$(awk '$1 ~ /^commander:/ { last = $1 } END { print substr(last, 11) }' "$STATE" 2>/dev/null)
    [[ $is != "${was:-ok}" ]] || return 0
    if [[ $is == stale && $MODE == loop && $DRY_RUN == 0 ]]; then
        commander_waited || return 0
    fi
    case $is in
        stale) text="the timed run has not succeeded since $(stamp_of "$succeeded"): see refresh.log in its state folder" ;;
        failed) text="the last refresh failed: see refresh.log in its state folder" ;;
        person) text="needs a person: the four priority decks are admitted and their games must be recorded (docs/reference/proofs.md)" ;;
        ok) text="cleared: the timed run succeeded again"
            [[ -f $file ]] || text="cleared: no timed run is set up here any more" ;;
    esac
    if [[ $MODE != loop ]]; then
        echo "COMMANDER-REFRESH $text"
    elif [[ $DRY_RUN == 1 ]]; then
        emit_once "commander:$is" COMMANDER-REFRESH "$text"
    else
        emit COMMANDER-REFRESH "$text" || return 0
        state_put "commander:$is"
    fi
}

# ---- the scheduled workflows of main --------------------------------------------

# check_scheduled — of this repository and of the client. Returns 4 (pause the loop)
# when GitHub refused a read for a short while.
check_scheduled() {
    [[ $MODE == loop && $DRY_RUN == 0 && $REPO == "$DEFAULT_REPO" ]] || return 0
    scheduled_of "$REPO" "$DIR/scheduled.json" "$WORKFLOWS" scheduled "of main" || return
    [[ -z $CLIENT_REPO ]] || scheduled_of "$CLIENT_REPO" "$DIR/scheduled-client.json" - scheduled-client "of $CLIENT_REPO"
}

# scheduled_of <repo> <record> <workflow dir or -> <state key> <words for an error> — the
# one read that is due (the helper says which), its events, and the record. Returns 4 (pause the loop) when GitHub refused it for a short while. A
# used-up hourly quota of the REST API returns 0: merges use GraphQL and go on, and the
# next of these reads is a quarter of an hour away.
scheduled_of() {
    local repo=$1 record=$2 folder=$3 key=$4 of=$5
    local what kind id workflow='' path answer=$JSON failed=0 lines line
    [[ $folder == - || -d $folder ]] || return 0
    what=$("$PYTHON" -I "$SCHEDULED" plan "$record" "$(now)" "$folder") || return 0
    read -r kind id workflow <<<"${what%$'\r'}"
    case $kind in
        list)
            if [[ $id == after ]]; then
                path="actions/workflows/$workflow/runs?branch=main&status=completed&per_page=20" kind=$id
            else
                path="actions/runs?branch=main&event=$id&status=completed&per_page=100" kind=$id workflow=''
            fi ;;
        logs) path="actions/runs/$id/logs" ;;
        *) return 0 ;;
    esac
    gh api -X GET -i "repos/$repo/$path" </dev/null >"$JSON" 2>"$ERR" || failed=1
    if refused scheduled core "$failed" "$ERR" "$JSON"; then
        [[ $REFUSAL_KIND == quota ]] || return 4
        say "the REST quota is used up: the scheduled runs are read later"
        return 0
    fi
    if ((failed)); then
        say "could not read the scheduled runs $of: $(clip "$(head -c 300 "$ERR" | tr '\n' ' ')")"
        answer=-
    fi
    lines=$("$PYTHON" -I "$SCHEDULED" apply "$record" "$record.next" "$folder" "$repo" "$kind" "$answer" ${workflow:+"$workflow"}) || return 0
    while IFS= read -r line; do
        line=${line%$'\r'}
        case $line in
            SCHEDULED-*) emit "$line" || return 0 ;;   # not recorded: said again
            UNREAD) event_hourly "$key" ERROR "could not read the scheduled runs $of; still trying" ;;
        esac
    done <<<"$lines"
    mv -f "$record.next" "$record" || say "could not keep the record of the scheduled runs"
    return 0 # never counted as a failed read of the pull requests
}

# ---- the state file: "<key> <epoch>" per line ---------------------------------

state_put() { state_put_at "$1" "$(now)"; }
# state_last <key> — the last time recorded for it, 0 when none
state_last() { awk -v key="$1" '$1 == key && $2 ~ /^[0-9]+$/ { last = $2 } END { print last + 0 }' "$STATE" 2>/dev/null || echo 0; }
state_put_at() { [[ $DRY_RUN == 1 ]] || echo "$1 $2" >>"$STATE"; }

state_prune() {
    [[ $DRY_RUN == 0 && -f $STATE ]] || return 0
    local cutoff quiet tmp=$STATE.$$
    cutoff=$(($(now) - KEEP_STATE))
    quiet=$(($(now) - KEEP_QUIET))
    awk -v cutoff="$cutoff" -v quiet="$quiet" '$1 ~ /^(commander|track|over|open|ready|contract|draft-red|draft-conflict|draft-excluded|draft-wake|draft-published|still-working|dpend|hung|hseen|hhead|hclear|tstart|quiet|quiet-approved|held|held-head|watch|review-started|reviewed|review-unknown|review-labels-unknown|enqueued|dropped|requeued|approval-note|try:approve|carried|runner-checked|runner-loss|runner-retried|runner-repeated|runner-retry-failed|runner-spent|runner-silent|runner-done):/ || $2 + 0 >= ($1 ~ /^(needs|cleared):/ ? quiet : cutoff)' "$STATE" >"$tmp" && mv "$tmp" "$STATE"
}

# ---- events, processes --------------------------------------------------------

stamp_of() { date -u -d "@$1" +%Y-%m-%dT%H:%M:%SZ; }
stamp() { stamp_of "$(now)"; }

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

# await <pid> — waits for a child, also when a signal interrupts the wait; returns the
# child's status (128 + the signal if one arrives just as the child ends).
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
    local marker=$1 recorded child=$BASHPID latest=$((SECONDS + 10))
    shift
    while :; do
        recorded=$(tail -1 "$marker" 2>/dev/null)
        [[ ${recorded%$'\r'} != "$child" ]] || break
        ((SECONDS < latest)) && kill -0 "$$" 2>/dev/null || return 1
        sleep 0.1
    done
    exec "$@"
}

# The signal to stop only sets a flag. It touches no child: work in progress must drain,
# and Bash cannot always say whether a child still runs. When a trapped signal ends the
# wait builtin at the moment the child exits, Bash drops the exit it has just read and
# lists that child as running for good.
request_stop() { STOP=1; }

# guard_held — this shell's lock guard still runs. Without it the lock of DIR is free and
# --stop cannot tell this shell from a stranger, so the loop ends itself.
guard_held() { ((!LOCKED)) || kill -0 "$GUARD_PID" 2>/dev/null; }

# nap <seconds> — between two passes; a signal to stop, or the end of the lock guard,
# ends it within two seconds.
# A signal can always arrive between the last look at STOP and the start of a wait, and
# then does not interrupt it. So no single wait is long, and none is for a background
# child.
nap() {
    local left=$1 slice
    if [[ -n ${SHEPHERD_SLEEP:-} ]]; then
        # The tests' stand-in is told of the whole wait, once.
        ((STOP != 0)) || $SLEEP "$left"
        return 0
    fi
    while ((STOP == 0 && left > 0)) && guard_held; do
        slice=$((left < 2 ? left : 2))
        sleep "$slice"
        left=$((left - slice))
    done
}

wait_for_prune() {
    local pruning=''
    if [[ -f $DIR/pruning ]]; then
        read -r pruning <"$DIR/pruning"
        while alive "$pruning" pr-shepherd; do sleep 1; done
    fi
}

# ---- who may be signalled ---------------------------------------------------------
# A process id is used again, so DIR/pid alone says nothing about the process that has
# it now. The owner of DIR is the process whose lock guard (take_dir) holds DIR/lock:
# only that one is ever signalled. A loop of an earlier version has the same guard.

# proc_read <pid> — sets P_PARENT and P_STARTED (the start time, which tells two
# processes of one id apart); fails for a process that has ended.
proc_read() {
    local line='' field=()
    { IFS= read -r line <"/proc/$1/stat"; } 2>/dev/null
    read -r -a field <<<"${line##*) }"
    [[ ${#field[@]} -gt 19 && ${field[0]} != [ZX] ]] || return 1
    P_PARENT=${field[1]} P_STARTED=${field[19]}
}

command_line() { { tr '\0' ' ' <"/proc/$1/cmdline"; } 2>/dev/null; }

# owns_dir <pid> — a lock guard of DIR runs under that process: the guard is its child,
# or the child of a subshell of it (a fork, so with the same command line).
owns_dir() {
    local proc guard args i file own
    own=$(command_line "$1")
    [[ $own == *pr-shepherd* ]] || return 1
    for proc in /proc/[0-9]*; do
        args=()
        { mapfile -d '' args <"$proc/cmdline"; } 2>/dev/null
        for ((i = 2; i < ${#args[@]} - 1; i++)); do
            [[ ${args[i]} == hold && ${args[i - 2]} == -c ]] || continue
            file=${args[i + 1]}
            # A relative --dir is relative to the directory of the shepherd.
            [[ $file == /* || $file == [A-Za-z]:* ]] || file=/proc/$1/cwd/$file
            [[ $file -ef $DIR/lock ]] || continue
            guard=${proc#/proc/}
            proc_read "$guard" || continue
            [[ $P_PARENT != "$1" ]] || return 0
            guard=$P_PARENT
            [[ $(command_line "$guard") == "$own" ]] && proc_read "$guard" &&
                [[ $P_PARENT == "$1" ]] && return 0
        done
    done
    return 1
}

# dir_locked — some process holds the lock of DIR.
dir_locked() {
    [[ -e $DIR/lock ]] || return 1
    "$PYTHON" -I -c "$LOCK_CODE" probe "$DIR/lock"
    case $? in
        75) return 0 ;;
        0) return 1 ;;
    esac
    say "cannot tell whether $DIR is locked: nothing was signalled"
    exit 4
}

# stop_loop — asks the loop on DIR to stop and waits until it has. Exits 4, with nothing
# signalled, when the lock of DIR is held and its owner cannot be told.
stop_loop() {
    local pid started tries=0
    while :; do
        pid=''
        [[ ! -f $DIR/pid ]] || read -r pid <"$DIR/pid"
        # The start time is read before and after the proof: both are of one process.
        if [[ $pid =~ ^[0-9]+$ ]] && proc_read "$pid"; then
            started=$P_STARTED
            if owns_dir "$pid" && proc_read "$pid" && [[ $P_STARTED == "$started" ]]; then
                break
            fi
        fi
        if ! dir_locked; then
            pid=''
            break
        fi
        # A loop that is starting has the lock before it has written its id.
        if ((++tries >= ${SHEPHERD_OWNER_TRIES:-30})); then
            say "$DIR is locked, but process ${pid:-(none recorded)} cannot be verified as its owner: nothing was signalled"
            exit 4
        fi
        sleep 1
    done
    if [[ -z $pid ]]; then
        wait_for_prune
        local marker child
        for marker in "$DIR"/refreshing/* "$DIR"/drafting/*; do
            [[ -f $marker ]] || continue
            child=$(tail -1 "$marker")
            while draft_child_alive "${child%$'\r'}"; do sleep 1; done
        done
        say "no loop is running on $DIR"
        return 0
    fi
    say "asking the loop (process $pid) to stop; it finishes a running refresh or prune first"
    kill -TERM "$pid" 2>/dev/null
    # Git Bash works a start time out from the boot time, which a clock step moves: a
    # process that still has the lock guard of DIR is the owner, whatever its time reads.
    while proc_read "$pid" && [[ $P_STARTED == "$started" ]] || owns_dir "$pid"; do sleep 1; done
    say "stopped"
}

# The kernel releases this lock even after a hard kill. The PID file only names the
# shell --stop looks at first; it grants no ownership and alone allows no signal.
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
#   RED number head-sha detail     report a required failure from the open-list read
#   HUNG number key detail         report a job still running past its limit
#   LOSS number head-sha run jobs  inspect terminal failed jobs for a lost machine
#   LOSSWAIT number run            a retry was asked for and GitHub still shows the old attempt
#   LOSSSPENT number run           a job of the run has lost its machine twice
#   LOSSLATE number key job min    a retry has not finished after an hour
#   REC key [epoch]    a fact to put in the state file (when this is no dry run)
#   TRACK key          a tracking fact to save before writes can be refused
#   SNAP number hold-hash comment-hash     guards for newly owed writes
#   OWED number kind reason                replay only if the reason is "-"
# action: none | wake:<kind> | label:<kind> | refresh:<kind>, kind red, conflict, drop,
# noci, giveup.
classify() {
    local json=$1
    shift
    local routes=$ROUTES
    [[ $REPO == "$DEFAULT_REPO" ]] || routes=''
    SHEPHERD_CHECKOUT="$SCRIPT_DIR" SHEPHERD_BASH="$BASH" SHEPHERD_LIMITS="$SCRIPT_DIR/../scripts/ci-slow-legs.py" \
    SHEPHERD_CARRY="$CARRY" SHEPHERD_CARRY_URL="${SHEPHERD_CARRY_URL:-https://github.com/$REPO.git}" \
    SHEPHERD_CARRY_DIR="$DIR" \
    SHEPHERD_REPO="$REPO" SHEPHERD_DRY="$DRY_RUN" "$PYTHON" -I - "$json" "$STATE" "$(now)" "$CI_JOBS" "$GRACE|$NOCI_AFTER|$BT_AFTER|$STUCK_AFTER|$IDLE_AFTER|$DROP_GRACE|$DROP_MAX_AGE|$RETRY_AFTER|$MAX_TRIES|$NEEDS_LABEL|$WATCH_LABEL|$UNQUEUED_AFTER|$UNMERGEABLE_AFTER|$HOLD_LABEL|$AHEAD_MAX|$((QUIET_AFTER * 60))|$DRAFT_QUIET|$((REVIEW_QUIET * 60))|$REVIEW_MARKER|$RED_AFTER" "$routes" "$DIR/owed" "$@" <<'PY'
import hashlib, json, os, re, runpy, subprocess, sys
from datetime import datetime, timezone
from functools import lru_cache

path, state_path, now, ci_jobs, knobs = sys.argv[1:6]
routes_path, owed_dir = sys.argv[6:8]
explicit = {int(a.lstrip('#')) for a in sys.argv[8:]}
named = {int(a) for a in os.environ.get('SHEPHERD_NAMED', '').split()}
now = int(now)
(grace, noci_after, bt_after, stuck_after, idle_after, drop_grace, drop_max, retry_after, max_tries,
 needs_label, watch_label, unqueued_after, unmergeable_after, hold_label, ahead_max, quiet_after,
 draft_quiet, review_quiet, review_marker, red_after) = knobs.split('|')
unqueued_after, unmergeable_after, ahead_max, quiet_after, draft_quiet, review_quiet, red_after = map(
    int, (unqueued_after, unmergeable_after, ahead_max, quiet_after, draft_quiet, review_quiet, red_after))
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

# Use the base and head from the poll. Reading more pages without checking both
# could give the reviewer a list from a different revision.
FILE_PAGES = """
query($owner: String!, $name: String!, $number: Int!, $endCursor: String) {
  repository(owner: $owner, name: $name) {
    pullRequest(number: $number) {
      headRefOid baseRefOid changedFiles
      files(first: 100, after: $endCursor) {
        pageInfo { hasNextPage endCursor }
        nodes { path changeType }
      }
    }
  }
}
"""
FILE_LIMIT = 3000

def git_read(*args):
    # A partial clone must not fetch objects merely to choose a reviewer, and no
    # GIT_ variable chooses the repository or its objects.
    env = {k: v for k, v in os.environ.items() if not k.startswith('GIT_')}
    return subprocess.run(['git', '-C', os.environ['SHEPHERD_CHECKOUT'], *args],
                          env={**env, 'GIT_NO_LAZY_FETCH': '1'},
                          stdin=subprocess.DEVNULL, capture_output=True, timeout=15, check=True).stdout

def local_files(pr):
    base, head = pr.get('baseRefOid') or '', pr['headRefOid']
    if not all(re.fullmatch('[0-9a-f]{40}', oid) for oid in (base, head)):
        return []
    try:
        bases = git_read('merge-base', '--all', base, head).split()
        if len(bases) != 1:
            return []
        diff = git_read('diff', '--name-status', '-z', '--find-renames', '--no-ext-diff',
                        bases[0].decode('ascii'), head, '--')
        fields = iter(diff.decode('utf-8').rstrip('\0').split('\0')) if diff else iter(())
        nodes = []
        for status in fields:
            path = next(fields)
            renamed = status.startswith('R')
            nodes.append({'path': next(fields) if renamed else path,
                          'changeType': 'RENAMED' if renamed else status})
        return nodes
    except (OSError, ValueError, StopIteration, subprocess.SubprocessError):
        return []

def further_files(pr, cursor):
    owner, name = os.environ['SHEPHERD_REPO'].split('/')
    try:
        # Through bash, which finds the gh the rest of the watcher uses: Windows
        # would not find a script of that name on PATH (the suite's stand-in).
        pages = json.loads(subprocess.run(
            [os.environ['SHEPHERD_BASH'], '-c', 'exec gh "$@"', 'gh',
             'api', 'graphql', '--paginate', '--slurp', '-f', 'query=' + FILE_PAGES,
             '-f', 'owner=' + owner, '-f', 'name=' + name,
             '-F', 'number=%d' % pr['number'], '-f', 'endCursor=' + cursor],
            stdin=subprocess.DEVNULL, capture_output=True, timeout=60, check=True).stdout)
        nodes, more = [], True
        for page in pages:
            pull = page['data']['repository']['pullRequest']
            if page.get('errors') or any(pull[key] != pr[key] for key in ('headRefOid', 'baseRefOid', 'changedFiles')):
                return []
            files = pull['files']
            nodes.extend(files['nodes'])
            more = files['pageInfo']['hasNextPage']
        return nodes if not more else []
    except (OSError, ValueError, KeyError, TypeError, AttributeError, subprocess.SubprocessError):
        return []

def route_for(pr):
    if route_error:
        return 'route architect (%s)' % route_error
    files = pr.get('files') or {}
    nodes, info = files.get('nodes') or [], files.get('pageInfo') or {}
    count = pr.get('changedFiles')

    def complete(paths):
        if not count or len(paths) != count:
            return False
        unique = {n['path'] for n in paths if isinstance(n, dict) and isinstance(n.get('path'), str)
                  and n['path'] and isinstance(n.get('changeType'), str)}
        return len(unique) == count

    if info.get('hasNextPage') or not complete(nodes):
        cursor = info.get('endCursor')
        more = further_files(pr, cursor) if cursor and info.get('hasNextPage') and count and count <= FILE_LIMIT else []
        nodes = nodes + more if more and complete(nodes + more) else local_files(pr)
        if not complete(nodes):
            problem = 'more changed files than the poll could read' if count and count > 100 else 'its files could not be read'
            return 'route architect (%s)' % problem

    for pattern, reason in routes:
        for node in nodes:
            if pattern.search(node['path']):
                return 'route architect (%s: %s)' % (reason, node['path'])
    if any(node['changeType'] == 'RENAMED' for node in nodes):
        return 'route architect (GitHub lists only the new path of renamed files)'
    return 'route reviewer'

# Only an unedited issue comment can be a verdict. The newest trusted record
# supersedes earlier ones, even when the branch returns to an earlier commit.
APPROVAL = re.compile(r'<!-- review:approved ([0-9a-fA-F]{40}) -->(?=\r?\n|\Z)')
APPROVERS = ('OWNER', 'MEMBER', 'COLLABORATOR')
HOLDS_READ = 20   # the label events the poll reads: all newer than the approval is unknown
APPROVED_HOLD_WAIT = 12 * 3600
WORKING_AFTER = 3 * 3600   # a draft whose builder is still at work, this long after its commit

def approval_of(pr):
    start = approval = None
    for c in pr['comments']['nodes']:
        login = (c.get('author') or {}).get('login')
        if not login or c.get('authorAssociation') not in APPROVERS:
            continue
        body = c['body'] or ''
        original = (c['lastEditedAt'] is None and not c['isMinimized']
                    and c['createdAt'] == c['updatedAt'])
        if original and body.startswith(review_marker):
            start = (login, epoch(c['createdAt']))
            approval = None
        match = APPROVAL.match(body)
        if not match:
            continue
        when = epoch(c['createdAt'])
        valid = (original and body.count('<!-- review:approved') == 1
                 and start and start[0] == login and start[1] < when)
        approval = (match.group(1).lower(), when, valid)
    return approval

BOT = 'github-actions[bot]'   # who .github/workflows/merge-rows.yml commits as
SINCE_READ = 10               # the events the poll reads of those that cancel an approval

def by_the_bot(commit):
    # What GitHub reports, not the names in the commit. An extra condition, never the proof.
    return all(((commit.get(who) or {}).get('user') or {}).get('login') == BOT for who in ('author', 'committer'))

# Whether the approval of approved_sha holds for the head of pr (the header, "One later
# head keeps the approval"). (main commit, '') when it does; (None, why not) else, and
# why is '' for an ordinary push.
def carry(*facts):
    # An error here is a no for this pull request. It must not end the pass for the others.
    try:
        return prove_carry(*facts)
    except Exception as error:
        return None, 'the proof failed: %s' % type(error).__name__

def prove_carry(pr, commit, approved_sha, approved_at, trusted_at):
    if not by_the_bot(commit):
        return None, ''
    if trusted_at >= approved_at or any(
            c.get('authorAssociation') in APPROVERS and (c['body'] or '').lstrip().startswith(review_marker)
            and epoch(c['createdAt']) >= approved_at for c in pr['comments']['nodes']):
        return None, 'a review started after the approval'
    since = (pr.get('since') or {}).get('nodes')
    if since is None or (len(since) >= SINCE_READ and epoch(since[0]['createdAt']) >= approved_at):
        return None, 'the events since the approval were not all read'
    after = [e for e in since if epoch(e['createdAt']) >= approved_at]
    # Only a queue removal has a reason, so any other event fails the reason test.
    if len(after) > 1 or any((e.get('reason') or '').lower() != 'merge_conflict'
                             or epoch(e['createdAt']) > epoch(commit['committedDate']) for e in after):
        return None, 'more than one queue conflict removal happened since the approval'
    objects = os.environ.get('SHEPHERD_CARRY_ALTERNATE')
    if objects is None:
        # Borrow the local checkout's objects only when there is a carry to prove.
        try:
            objects = git_read('rev-parse', '--path-format=absolute', '--git-common-dir').decode('utf-8').strip() + '/objects'
        except (OSError, ValueError, subprocess.SubprocessError):
            objects = ''
    try:
        done = subprocess.run(
            [sys.executable, '-I', os.environ['SHEPHERD_CARRY'], '--url', os.environ['SHEPHERD_CARRY_URL'],
             '--dir', os.environ['SHEPHERD_CARRY_DIR'], '--approved', approved_sha,
             '--head', pr['headRefOid'], '--alternate', objects],
            stdin=subprocess.DEVNULL, capture_output=True, text=True, timeout=900)
    except (OSError, KeyError, subprocess.TimeoutExpired):
        return None, 'the proof could not be run'
    said = done.stdout.strip()
    proved = re.fullmatch(r'CARRY ([0-9a-f]{40}) ([0-9]+)', said)
    if done.returncode or not proved:
        return None, said[3:] if said.startswith('NO ') else 'the proof gave no answer'
    if approved_at < int(proved[2]):
        return None, 'the approval predates the commit it names'
    return proved[1], ''

def trusted_start(c):
    login = (c.get('author') or {}).get('login')
    return bool(login and c.get('authorAssociation') in APPROVERS and c['lastEditedAt'] is None
                and not c['isMinimized'] and c['createdAt'] == c['updatedAt']
                and (c['body'] or '').startswith(review_marker))

def built_by(pr):
    body = pr.get('body') or ''
    said = re.search(r'(?im)^[ \t]*(?:built[ -]by:|\*\*built[ -]by:\*\*)[ \t]*(claude|codex)\b', body)
    return said.group(1).lower() if said else 'unknown'

def ready(pr, number, sha, why, auto, review_unknown):
    if review_unknown:
        kind = 'green draft' if pr['isDraft'] else 'green'
        waiting = kind + '; check older comments for a review start before assigning a reviewer'
        if 'review-unknown:%d:%s' % (number, sha) not in state:
            out('PR', number, 'WAITING', waiting, 'wake:review-unknown', sha, waiting, '0')
        return
    builder = built_by(pr)
    other = {'claude': ', review with codex', 'codex': ', review with claude'}.get(builder, '')
    why = '%s; %s; built by %s%s' % (why, route_for(pr), builder, other)
    out('PR', number, 'READY', why, 'wake:ready', sha, why, '1' if auto else '0')

state = {}
over = set()
# What the file says in the order it was written: the head each draft had when it was last
# seen (hseen, a new line for each change of head, so that A then B then A starts again),
# and the head each held pull request had (hhead, ended by hclear when the hold went).
head_seen, held_head = {}, {}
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
                elif kind == 'hseen':
                    number, _, seen_sha = number.partition(':')
                    head_seen[int(number)] = (seen_sha, int(when))
                elif kind == 'hhead':
                    number, _, seen_sha = number.partition(':')
                    held_head[int(number)] = seen_sha
                elif kind == 'hclear':
                    held_head.pop(int(number), None)
except FileNotFoundError:
    pass

def epoch(text):
    return int(datetime.strptime(text, '%Y-%m-%dT%H:%M:%SZ').replace(tzinfo=timezone.utc).timestamp())

def clean(text):
    return re.sub(r'[\x00-\x1f]+', ' ', str(text)).strip()

# Approved heads are printed, and so enqueued, before anything else: a refresh can run
# for many minutes, and the labels and checks read by this poll would be old after it.
enqueues, lines = [], []
def out(*fields):
    text = US.join(clean(x) for x in fields)
    (enqueues if len(fields) > 4 and fields[4].startswith('approve:') else lines).append(text)

def short(sha):
    return sha[:7]

# A loop remembers the pull requests it saw held, and the ones it has reported as
# merged or closed (#5975).
loop = os.environ.get('SHEPHERD_LOOP') == '1'
def reported(number):
    return str(number) in over

RED = ('FAILURE', 'TIMED_OUT', 'STARTUP_FAILURE')
CONTRACT = 'client-contract'   # not required: the engine change against the client
# The workflow file of tools/test-remote.sh, whose dispatched runs are no check of a
# head. Matched by file, not by name: any workflow may call itself 'Remote tests'.
REMOTE = '/actions/workflows/remote-tests.yml'

# (name, green, red) of one check run or status context.
def judge(node):
    if 'name' in node:
        done = node['status'] == 'COMPLETED'
        conclusion = node['conclusion'] or ''
        return node['name'], done and conclusion in ('SUCCESS', 'NEUTRAL', 'SKIPPED'), done and conclusion in RED
    return node['context'], node['state'] == 'SUCCESS', node['state'] in ('FAILURE', 'ERROR')

# 'ready' when all checks are green, 'contract' when only client-contract is
# red, and 'required' when only required checks are known to have passed.
def head_verdict(nodes, complete):
    if not complete:
        return ''
    checks = [judge(n) for n in nodes]
    succeeded = {n['name'] for n in nodes if 'name' in n and n['status'] == 'COMPLETED' and n['conclusion'] == 'SUCCESS'}
    succeeded |= {n['context'] for n in nodes if 'context' in n and n['state'] == 'SUCCESS'}
    if 'build-test' not in succeeded or not any(dco_re.match(n) for n in succeeded):
        return ''
    rest = [(name, green, red) for name, green, red in checks if not green]
    if any(name == 'build-test' or dco_re.match(name) for name, _, _ in rest):
        return ''
    if not rest:
        return 'ready'
    return 'contract' if all(name == CONTRACT and red for name, green, red in rest) else 'required'

def check_suite(node):
    return node.get('checkSuite') or {}

def ci_run(node):
    return (check_suite(node).get('workflowRun') or {}).get('runNumber', 0)

# '' for a check that no Actions workflow made.
def workflow_of(node):
    return ((check_suite(node).get('workflowRun') or {}).get('workflow') or {}).get('name') or ''

# A job of a dispatched run of that file. GitHub leaves dispatched runs out of the
# rollup today; this keeps them out should it stop doing so.
def remote_test(node):
    run = check_suite(node).get('workflowRun') or {}
    return (run.get('event') == 'workflow_dispatch'
            and ((run.get('workflow') or {}).get('resourcePath') or '').endswith(REMOTE))

def check_finished(node):
    return (node['status'] == 'COMPLETED' if 'name' in node
            else node['state'] not in ('PENDING', 'EXPECTED'))

def current_check_nodes(commit, sha):
    if not commit or commit['oid'] != sha or not commit['statusCheckRollup']:
        return [], False
    contexts = commit['statusCheckRollup']['contexts']
    nodes = [n for n in contexts['nodes'] if n and ('name' in n or 'context' in n)]
    complete = len(nodes) == len(contexts['nodes']) and not contexts.get('pageInfo', {}).get('hasNextPage')
    nodes = [n for n in nodes if not remote_test(n)]
    # The same head can have multiple CI runs after a reopen. Use the workflow's
    # run number to drop jobs that appear only in an older run. Run numbers count
    # within one workflow, and two workflows may name a job alike.
    latest_run = {}
    for n in nodes:
        if ci_re.match(n.get('name', '')):
            latest_run[workflow_of(n)] = max(latest_run.get(workflow_of(n), 0), ci_run(n))
    latest = {}
    for n in nodes:
        if 'name' in n:
            name = n['name']
            if ci_re.match(name) and ci_run(n) < latest_run[workflow_of(n)]:
                continue
            start = n.get('startedAt')
            # A queued retry in the same suite may have no start time yet.
            rank = (check_suite(n).get('createdAt', ''), not start and not check_finished(n),
                    start or n.get('completedAt') or '')
            key = ('check', workflow_of(n), name)
        else:
            rank = (n.get('createdAt') or '',)
            key = ('status', '', n['context'])
        # If timing cannot distinguish attempts, a successful result cannot
        # override a pending or failed result.
        _, green, red = judge(n)
        rank += (not check_finished(n), not green, red, n.get('conclusion') != 'SUCCESS')
        if key not in latest or rank > latest[key][0]:
            latest[key] = (rank, n)

    # build-test follows the legs. An aggregate from before a newer leg has
    # finished (or while it still runs) cannot tell us how the retry ended.
    for gate_key in [k for k in latest if k[0] == 'check' and k[2] == 'build-test']:
        gate = latest[gate_key][1]
        if not check_finished(gate):
            continue
        gate_ended = gate.get('completedAt') or ''
        if any(kind == 'check' and flow == gate_key[1] and name != 'build-test' and ci_re.match(name)
               and (not check_finished(n) or (gate_ended and (n.get('completedAt') or '') > gate_ended))
               for (kind, flow, name), (_, n) in latest.items()):
            del latest[gate_key]
    return [n for _, n in latest.values()], complete

# The failed checks that are due to be said, as one text; '' for none or
# not yet. Required are the CI jobs and dco; client-contract is only named beside one.
def red_checks(nodes, complete):
    checks = [(judge(n), n) for n in nodes]
    failed = [(name, n) for (name, _, red), n in checks
              if red and (ci_re.match(name) or dco_re.match(name))
              and check_suite(n).get('conclusion') != 'CANCELLED']
    if not failed:
        return ''
    names_present = {name for (name, _, _), _ in checks}
    finished = (all(map(check_finished, nodes)) and 'build-test' in names_present
                and any(dco_re.match(name) for name in names_present) and complete)
    ended = [epoch(t) for t in (n.get('completedAt') or n.get('createdAt') for _, n in failed) if t]
    if not finished and not (ended and now - min(ended) >= red_after):
        return ''
    names = sorted({name for name, _ in failed} | {name for (name, _, red), _ in checks if red and name == CONTRACT})
    return listed(names)

# The CI legs of the head that a time limit may have ended, as "id=name;...":
# GitHub cancels a job at its timeout-minutes, and a guards leg fails itself 2
# minutes before. The annotation that tells which is read before RED is written.
def limit_suspects(nodes):
    return ';'.join(sorted('%s=%s' % (n['databaseId'], n['name']) for n in nodes
                           if n.get('databaseId') and n.get('name') != 'build-test' and ci_re.match(n.get('name', ''))
                           and (n.get('conclusion') == 'CANCELLED' or (n.get('conclusion') == 'FAILURE'
                                and n['name'].startswith('bot-server-gate (guards-')))))

RUNNER_WAIT = 3600   # how long a retry may take before the session is told

def runner_losses(number, sha, nodes):
    """Group new failed jobs by completed run, and time the retries already asked for.
    A job is identified across attempts by workflow and name."""
    repo = os.environ['SHEPHERD_REPO']
    pattern = re.compile(r'https://github\.com/%s/actions/runs/([0-9]+)' % re.escape(repo), re.I)
    groups = {}
    for n in nodes:
        suite = check_suite(n)
        run = suite.get('workflowRun') or {}
        url = pattern.fullmatch(run.get('url') or '')
        job, name = str(n.get('databaseId') or ''), n.get('name')
        workflow = (run.get('workflow') or {}).get('resourcePath') or workflow_of(n)
        if (not url or run.get('event') not in ('pull_request', 'pull_request_target')
                or not job.isascii() or not job.isdigit()
                or not name or name == 'build-test' or not workflow):
            continue
        identity = hashlib.sha256(repr((workflow.split('@', 1)[0], name)).encode()).hexdigest()
        key = '%d:%s:%s' % (number, sha, identity)
        retried = max(state.get('runner-retried:' + key, [0]))
        if retried and 'runner-done:' + key not in state and 'runner-silent:' + key not in state:
            if check_finished(n) and 'runner-loss:' + job not in state:
                out('REC', 'runner-done:' + key)
            elif now - retried >= RUNNER_WAIT:
                out('LOSSLATE', number, key, clean(name), str((now - retried) // 60))
                continue
        if (suite.get('status') != 'COMPLETED' or not check_finished(n)
                or n.get('conclusion') not in ('FAILURE', 'CANCELLED')):
            continue
        if 'runner-spent:' + job in state:
            out('LOSSSPENT', number, url[1])
            continue
        if 'runner-loss:' + job in state:
            if 'runner-silent:' + key not in state:
                out('LOSSWAIT', number, url[1])
            continue
        reads = state.get('runner-read:' + job, [])
        if ('runner-checked:' + job in state or len(reads) >= max_tries
                or now - max(reads, default=0) < retry_after):
            continue
        groups.setdefault(url[1], []).append((job, identity, clean(name)))
    for run, jobs in groups.items():
        out('LOSS', number, sha, run, json.dumps(jobs, ensure_ascii=False))

# A finished head whose only red is the build-test of a cancelled run: red_checks
# says nothing about it, unless a leg of that run hit its limit.
def cancelled_red(nodes, complete):
    return (complete and all(map(check_finished, nodes))
            and any(n.get('name') == 'build-test' and judge(n)[2] for n in nodes)
            and any(dco_re.match(judge(n)[0]) for n in nodes)
            and any(n.get('conclusion') == 'CANCELLED' and ci_re.match(n.get('name', '')) for n in nodes))

# Use the same per-leg limits as CI slow legs, including the guards matrix.
# Load only when a check might be hung and at most once in this pass.
@lru_cache(maxsize=1)
def job_limits():
    limits = {}
    try:
        reader = runpy.run_path(os.environ['SHEPHERD_LIMITS'])
        for path in (reader['ROOT'] / '.github' / 'workflows').glob('*.y*ml'):
            text = path.read_text(encoding='utf-8')
            if re.search(r'^  pull_request:|^on: pull_request$', text, re.M):
                limits.update(reader['leg_limits'](text))
        return reader['limit_of'], limits
    except OSError:
        # A checkout changing under the loop must not stop the rest of the watch.
        return None, {}

def hung_checks(nodes):
    pending = [n for n in nodes if not check_finished(n)]
    if len(pending) > 3:
        return
    for n in pending:
        run = check_suite(n).get('workflowRun') or {}
        if (n.get('status') != 'IN_PROGRESS' or not n.get('startedAt')
                or run.get('event') not in (None, 'pull_request')):
            continue
        elapsed = now - epoch(n['startedAt'])
        # A renamed or new check may be missing in the watcher's checkout.
        limit_of, limits = job_limits()
        minutes = limit_of and limit_of(limits, n['name'])
        if elapsed >= 60 * (minutes or 20):
            attempt = n.get('databaseId') or hashlib.sha256(
                repr((workflow_of(n), n['name'], n['startedAt'])).encode()).hexdigest()
            yield attempt, n['name'], elapsed // 60

def listed(names):
    return ', '.join(names[:8]) + (' and %d more' % (len(names) - 8) if len(names) > 8 else '')

enqueued_prs = {int(k.split(':')[1]) for k in state if k.startswith('enqueued:')}
tracked = {int(k.split(':')[1]) for k in state if k.startswith('track:')} if loop else set()
if explicit:
    tracked &= explicit | named

try:
    with open(path, encoding='utf-8') as f:
        data = json.load(f)
    pages = data if isinstance(data, list) else [data]
    if not pages or any(p.get('errors') for p in pages):
        raise ValueError('incomplete open list')
    repositories = [p['data']['repository'] for p in pages]
    prs = [repo['pullRequests'] for repo in repositories]
    if prs[-1]['pageInfo']['hasNextPage']:
        sys.exit('open list ended before the last page')
    # The last page has the latest read of the branch tip. Use it for every draft.
    main_oid = ((repositories[-1].get('mainRef') or {}).get('target') or {}).get('oid') or ''
except (OSError, ValueError, KeyError, TypeError, AttributeError):
    # An answer with errors or missing data. A refusal was told apart before this (refused,
    # from the response); nothing here searches text for one (#6162).
    text = ''
    try:
        pages = data if isinstance(data, list) else [data]
        text = json.dumps([p.get('errors', '') for p in pages])
    except (NameError, AttributeError):
        pass
    print(text or 'the answer holds no pull requests', file=sys.stderr)
    sys.exit(2)
if main_oid:
    out('MAIN', main_oid)

# Bind the two halves of a write to the same repository, label set and review.
# Compare GitHub events directly, never their timestamps against the local clock.
# The first write itself adds needs-agent for a comment and can add a queue entry.
def snapshot(pr, labels, kind, replay=False):
    reviews = [c for c in pr['comments']['nodes']
               if c['body'].startswith((review_marker, '<!-- review:approved'))]
    events = pr['labelled']['nodes']
    if kind == 'comment':
        # Only the one expected label event may have been added. It can
        # displace the oldest event from the 20 read by this poll.
        if replay:
            if not events or events[-1]['label']['name'] != needs_label:
                return None
            events = events[:-1]
        events = events[-(HOLDS_READ - 1):]
    fields = [os.environ['SHEPHERD_REPO'], pr['number'], pr['headRefOid'], pr['baseRefName'],
              pr['isCrossRepository'], pr['isMergeQueueEnabled'], pr['isDraft'],
              sorted(labels | ({needs_label} if kind == 'comment' else set())),
              events, pr['changes']['nodes'], reviews, kind]
    return hashlib.sha256(json.dumps(fields, sort_keys=True).encode()).hexdigest()

def check_owed(name, pr, kind):
    try:
        with open(os.path.join(owed_dir, name), encoding='utf-8') as f:
            sub, sha, when, text, auto, guard = f.read().splitlines()
        when = int(when)
        if not (re.fullmatch(r'[0-9a-f]{40}', sha) and re.fullmatch(r'[a-z-]+', sub) and auto in ('0', '1')):
            return 'unreadable'
    except (OSError, ValueError):
        return 'unreadable'
    if not pr:
        return 'closed'
    if pr['headRefOid'] != sha:
        return 'head'
    if not 0 <= now - when <= drop_max:
        return 'expired'
    labels = {n['name'] for n in pr['labels']['nodes']}
    if pr['labels']['pageInfo']['hasNextPage'] or pr['isDraft']:
        return 'incomplete or draft'
    if kind == 'hold':
        if hold_label not in labels:
            return 'gone'
        key = 'enqueued:%d:%s' % (pr['number'], sha)
    else:
        marker = '<!-- pr-shepherd:%s:%s -->' % (sub, sha)
        if any(marker in c['body'] for c in pr['comments']['nodes']):
            return 'done'
        if needs_label not in labels or hold_label in labels or pr['comments']['pageInfo']['hasPreviousPage']:
            return 'label or history'
        key = 'labelled:%s:%d:%s' % (sub, pr['number'], sha)
    if key not in state or guard != snapshot(pr, labels, kind, replay=True):
        return 'changed'
    return '-'

open_prs = {pr['number']: pr for page in prs for pr in page['nodes']}
for name in sorted(os.listdir(owed_dir)):
    match = re.fullmatch(r'([0-9]+)-(hold|comment)', name)
    if match:
        number, kind = int(match[1]), match[2]
        if not explicit or number in explicit or number in named:
            out('OWED', number, kind, check_owed(name, open_prs.get(number), kind))

seen_numbers = set()
for pr in (node for page in prs for node in page['nodes']):
    num = pr['number']
    if num in seen_numbers:
        continue
    seen_numbers.add(num)
    if explicit and num not in explicit and num not in named:
        continue
    labels = {n['name'] for n in pr['labels']['nodes']}
    complete_labels = not pr['labels']['pageInfo']['hasNextPage']
    if complete_labels:
        out('SNAP', num, snapshot(pr, labels, 'hold'), snapshot(pr, labels, 'comment'))
    # "hold" is a person's or an agent's: only removed after enqueue.
    # On a draft it changes nothing (#204): a draft is its builder's either way.
    held = hold_label in labels and not pr['isDraft']
    if loop and reported(num):
        out('TRACK', 'open:%d' % num)
    if loop and hold_label in labels and 'track:%d' % num not in state:
        out('TRACK', 'track:%d' % num)
    auto = pr['autoMergeRequest'] is not None
    queue = pr['mergeQueueEntry']
    sha = pr['headRefOid']
    # The same test as tools/orchestrator/start-review.sh in the umbrella.
    working = pr['isDraft'] and '<!-- builder:working -->' in (pr.get('body') or '').split('\n')[0]
    mergeability = pr['mergeable']
    conflicting = mergeability == 'CONFLICTING' or pr['mergeStateStatus'] == 'DIRTY'
    mergeable = mergeability == 'MERGEABLE' and not conflicting
    # GitHub can return UNKNOWN while it recomputes the result after main moves.
    mergeability_unknown = not (mergeable or conflicting)
    commit = pr['commits']['nodes'][0]['commit'] if pr['commits']['nodes'] else None
    comments = '\n'.join(c['body'] for c in pr['comments']['nodes'])
    # A conversion back to draft ends the review (#6214). Record the comment's
    # creation time so a delayed poll cannot put an older review after the conversion.
    # Treat a tie as potentially live since GitHub timestamps resolve to seconds.
    drafted_at = max((epoch(n['createdAt']) for n in pr['drafted']['nodes']), default=0)
    review_key = 'review-started:%d' % num
    recorded_at = max(state.get(review_key, [0]))
    visible_at = max((epoch(c['createdAt']) for c in pr['comments']['nodes']
                      if c['body'].lstrip().startswith(review_marker)), default=0)
    if visible_at > recorded_at:
        out('REC', review_key, visible_at)
    # The old state format only recorded when the watcher observed the comment.
    started_at = max(recorded_at, visible_at) or max(state.get('reviewed:%d' % num, [0]))
    reviewed = started_at > 0 and started_at >= drafted_at
    # If the oldest visible comment predates the conversion, so do the unread ones.
    oldest = min((epoch(c['createdAt']) for c in pr['comments']['nodes']), default=None)
    review_unknown = (not reviewed and pr['comments']['pageInfo']['hasPreviousPage']
                      and not (oldest is not None and oldest < drafted_at))
    # A start that counts as a live review for the quiet time: the same kind of comment
    # that an approval needs (trusted author, unedited), kept when it scrolls out of sight.
    visible_trusted = max((epoch(c['createdAt']) for c in pr['comments']['nodes'] if trusted_start(c)), default=0)
    recorded_trusted = max(state.get('tstart:%d' % num, [0]))
    if visible_trusted > recorded_trusted:
        out('REC', 'tstart:%d' % num, visible_trusted)
    trusted_at = max(visible_trusted, recorded_trusted)
    hold_on = hold_label in labels
    # A draft's head is watched from the first pass that sees it, clean or not: the
    # time it has stood still is what lets the watcher refresh it (#6178).
    first_seen = now
    if pr['isDraft']:
        seen = head_seen.get(num)
        if seen is None or seen[0] != sha:
            out('REC', 'hseen:%d:%s' % (num, sha))
        else:
            first_seen = seen[1]
    # The head a held pull request had when it was last seen, for a push that follows.
    held_before = held_head.get(num) if hold_on else None
    if hold_on and held_before != sha:
        out('REC', 'hhead:%d:%s' % (num, sha))
    elif complete_labels and not hold_on and num in held_head:
        out('REC', 'hclear:%d' % num)
    if loop and not complete_labels:
        out('PARTIAL', num)
    elif loop and not held and needs_label not in labels and not pr['isDraft'] and (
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
    # Keep the same state key when a pull request leaves or returns to draft.
    nodes, checks_complete = current_check_nodes(commit, sha)
    check_verdict = head_verdict(nodes, checks_complete)
    if checks_complete and queue is None and os.environ['SHEPHERD_REPO'] == 'Majik-Gaming/majik':
        runner_losses(num, sha, nodes)
    # The queue checks its merge commit separately. Only the current head's
    # complete rollup can tell us how many checks are still outstanding.
    if checks_complete and queue is None and needs_label not in labels:
        for attempt, name, minutes in hung_checks(nodes):
            key = 'hung:%d:%s:%s' % (num, sha, attempt)
            if key not in state:
                out('HUNG', num, key, '%s running %d min (%s)' % (name, minutes, short(sha)))
    # Said below, unless the watch's own red triage or NOT-ENQUEUED names the failure.
    red_why, red_legs, red_only_if_limit = '', '', ''
    red_noted = any(k.startswith('approval-note:red') and k.endswith(':%d:%s' % (num, sha)) for k in state)
    # A builder that died leaves its line in. Time only the commit that is still the head.
    if working and commit and commit['oid'] == sha and 'still-working:%d:%s' % (num, sha) not in state:
        silent = now - epoch(commit['committedDate'])
        if silent >= WORKING_AFTER:
            why = 'its text still says that the builder is at work, last commit %d min ago' % (silent // 60)
            out('PR', num, 'WAITING', why, 'wake:still-working', sha, why, '0')
    if not working and needs_label not in labels and not red_noted and 'draft-red:%d:%s' % (num, sha) not in state:
        red = red_checks(nodes, checks_complete)
        if not red and cancelled_red(nodes, checks_complete):
            red, red_only_if_limit = 'build-test', '1'
        if red:
            red_why = '%s (%s); built by %s' % (red, short(sha), built_by(pr))
            red_legs = limit_suspects(nodes)

    # Outside the watch, probe for a green pull request that nobody queued (#173).
    # Labels needs-agent and hold opt out.
    # A pull request taken out of the queue by a person, or dropped long ago, was
    # left alone on purpose.
    removed_before = bool(events) and events[0]['__typename'] == 'RemovedFromMergeQueueEvent'
    may_be_unqueued = (not pr['isDraft'] and not removed_before
                       and needs_label not in labels and hold_label not in labels)
    probe = not watched and may_be_unqueued
    # A --wake-on-merge pull request keeps this look too (naming it takes nothing
    # away): a session would otherwise wait for a merge nobody asked for.
    probe_named = num in named and not watched_anyway and may_be_unqueued

    # An approved head that went green is enqueued (#220). Never a draft, never on
    # red or unknown checks or unknown mergeability, never a head the approval does
    # not name. A reason not to is said once for each head; a wait (checks running,
    # mergeability being computed) is no decision and says nothing.
    approval = approval_of(pr)
    approved_sha, approved_at, valid_record = approval or (None, None, False)
    enqueued = 'enqueued:%d:%s' % (num, sha) in state
    # A drop used to go straight to pr-refresh.sh, which can itself re-enqueue
    # or push. Removing hold on success must not open that second path.
    managed = approval or num in enqueued_prs
    removed_at = epoch(events[0]['createdAt']) if removed_before else 0
    removed_why = clean(events[0].get('reason') or 'no reason given') if removed_before else ''
    # A merge takes the entry out of the queue a moment before the state flips.
    if managed and removed_why.lower() == 'merged':
        out('PR', num, 'WAITING', '(merged; GitHub still lists it as open)', 'none', sha, '', '0')
        continue
    truncated = pr['comments']['pageInfo']['hasPreviousPage'] and not pr['isDraft'] and (held or reviewed or removed_before)
    approval_needs_labels = False
    carried = None
    if not auto and queue is None and (approval or truncated or (managed and removed_before)):
        def note(slug, text):
            # Each drop is said, also when the same head or reason was reported before it.
            if removed_before:
                slug += '-%d' % removed_at
                text += ' (left the queue: %s)' % removed_why
            if 'approval-note:%s:%d:%s' % (slug, num, sha) not in state:
                out('PR', num, 'NOT-ENQUEUED', text, 'note:' + slug, sha, text, '0')
        changes = pr['changes']['nodes']
        # Labels put on since the approval: a hold among them is somebody's stop.
        holds = [h for h in pr['labelled']['nodes'] if approval and epoch(h['createdAt']) >= approved_at]
        # A drop of this head: after its approval, or after the watcher enqueued it.
        # An older removal is another head's. Each is recorded, so that a second one
        # is never answered with another try.
        drop_of_head = removed_before and (
            (approved_sha == sha.lower() and removed_at >= approved_at)
            or (enqueued and removed_at >= max(state['enqueued:%d:%s' % (num, sha)])))
        drops = set(state.get('dropped:%d:%s' % (num, sha), []))
        if drop_of_head and removed_at not in drops:
            out('REC', 'dropped:%d:%s' % (num, sha), removed_at)
        # A queue run can end on a slow runner alone. Such a drop of an approved head
        # that everything else still allows is judged from its run (requeue_dropped),
        # which enqueues it once more or says why not.
        why_removed = removed_why.lower()
        requeued = 'requeued:%d:%s' % (num, sha) in state
        if (drop_of_head and drops <= {removed_at} and not requeued
                and any(w in why_removed for w in ('fail', 'timeout', 'timed_out')) and 'conflict' not in why_removed
                and 'approval-note:removed-%d:%d:%s' % (removed_at, num, sha) not in state
                and now - removed_at <= drop_max
                and valid_record and approved_sha == sha.lower() and removed_at >= approved_at
                and os.environ['SHEPHERD_REPO'] == 'Majik-Gaming/majik' and pr['baseRefName'] == 'main'
                and not pr['isCrossRepository'] and pr['isMergeQueueEnabled'] and not pr['isDraft']
                and complete_labels and needs_label not in labels and not conflicting
                and not (held and (any(h['label']['name'] == hold_label for h in holds) or len(holds) == HOLDS_READ))
                and not (changes and epoch(changes[0]['createdAt']) > removed_at)
                and commit and commit['oid'] == sha and approved_at >= epoch(commit['committedDate'])
                # GitHub's own removals since the head commit: a lost or half-written
                # state file does not make a second drop look like the first.
                and not any(epoch(commit['committedDate']) <= epoch(r['createdAt']) < removed_at for r in pr['removals']['nodes'])
                and not any(judge(n)[2] for n in nodes)):
            if (mergeable and check_verdict == 'ready'
                    and {'build-test', 'dco'} <= {n.get('name') for n in nodes if n.get('conclusion') == 'SUCCESS'}
                    and any(n.get('name') == CONTRACT for n in nodes)):
                text = ('left the queue after enqueue: check the failed run or manual removal before retrying' if enqueued else
                        "the approval is older than the merge queue's removal of it: approve the head again (%s)" % short(sha))
                text += ' (left the queue: %s)' % removed_why
                out('PR', num, 'NOT-ENQUEUED', text, 'requeue:' + ('hold' if held else 'free'), sha, text,
                    '%d %d' % (removed_at, approved_at))
                continue
            if mergeability_unknown or not all(map(check_finished, nodes)):
                out('PR', num, 'WAITING', '(left the queue; judged once its checks and mergeability are known)', 'none', sha, '', '0')
                continue
        # A head pushed after the approval: the merge workflow's table merge keeps it.
        not_carried = ''
        if (valid_record and approved_sha != sha.lower() and not enqueued and not pr['isDraft']
                and os.environ['SHEPHERD_REPO'] == 'Majik-Gaming/majik' and pr['baseRefName'] == 'main'
                and not pr['isCrossRepository'] and pr['isMergeQueueEnabled'] and complete_labels
                and needs_label not in labels and not conflicting and commit and commit['oid'] == sha):
            carried, not_carried = carry(pr, commit, approved_sha, approved_at, trusted_at)
        if enqueued:
            if removed_before:
                note('removed', 'left the queue after enqueue: check the failed run or manual removal before retrying'
                     + (' (the watcher enqueued it again once already)' if requeued else ''))
                if approval and approved_at > removed_at:
                    note('again', 'approved again, but a head is enqueued once only: enqueue it by hand (%s)' % short(sha))
            elif now - max(state['enqueued:%d:%s' % (num, sha)]) >= retry_after:
                note('unqueued', 'was enqueued, but has no queue entry and auto-merge is off: check who switched it off')
        elif not approval:
            if truncated:
                note('window', 'older comments unavailable: check the review and post fresh records if needed')
            else:
                note('removed', 'left the queue without a visible approval: check the head before retrying')
        elif pr['isDraft']:
            note('draft', 'a draft is never enqueued (approved head %s)' % short(sha))
        elif not valid_record:
            note('invalid', 'need an unedited review start and a single fresh approval by the same reviewer')
        elif approved_sha != sha.lower() and not carried:
            note('stale', 'the approval names %s, the head is %s: a push followed it; it needs a new review' % (short(approved_sha), short(sha))
                 + (' (not carried: %s)' % not_carried if not_carried else ''))
        elif (os.environ['SHEPHERD_REPO'] != 'Majik-Gaming/majik' or pr['baseRefName'] != 'main'
              or pr['isCrossRepository'] or not pr['isMergeQueueEnabled']):
            note('target', 'only same-repository engine pull requests targeting the main merge queue are eligible')
        elif not complete_labels:
            note('labels', 'incomplete label list: check for needs-agent and hold')
            approval_needs_labels = True
        elif needs_label in labels:
            note('needs-agent', 'labelled needs-agent: an agent has it (approved head %s)' % short(sha))
        elif conflicting:
            note('conflict', 'conflicts with main: refresh it, then a reviewer approves the new head (%s)' % short(sha))
        elif removed_before and approved_at <= removed_at and not carried:
            note('removed', "the approval is older than the merge queue's removal of it: approve the head again (%s)" % short(sha))
        elif changes and approved_at <= epoch(changes[0]['createdAt']) and not carried:
            note('changed', 'approval must follow the last force push, restore, reopen, base change, ready or removal event')
        elif held and (any(h['label']['name'] == hold_label for h in holds) or len(holds) == HOLDS_READ):
            note('hold', 'hold was put on after the approval: remove it, or approve again (%s)' % short(sha))
        elif commit and commit['oid'] == sha and approved_at < epoch(commit['committedDate']) and not carried:
            note('predates', 'approval predates the head commit: check the commit clock and approve again')
        elif commit and commit['oid'] == sha:
            red = sorted(judge(n)[0] for n in nodes if judge(n)[2] or (
                n.get('status') == 'COMPLETED' and n.get('conclusion') and not judge(n)[1]))
            if red:
                note('red', 'checks failed on the approved head: ' + ', '.join(red))
                red_why = ''
            elif (mergeable and check_verdict == 'ready'
                  and {'build-test', 'dco'} <= {n.get('name') for n in nodes if n.get('conclusion') == 'SUCCESS'}
                  and any(n.get('name') == CONTRACT for n in nodes)):
                made = state.get('try:approve:%d:%s' % (num, sha), [])
                if len(made) >= max_tries:
                    out('PR', num, 'WAITING', '(gh pr merge failed %d times; reported)' % len(made), 'none', sha, '', '0')
                elif made and now - max(made) < retry_after:
                    out('PR', num, 'WAITING', '(gh pr merge failed %d s ago; trying again later)' % (now - max(made)), 'none', sha, '', '0')
                else:
                    detail, why = 'approved head %s is green and mergeable' % short(sha), short(sha)
                    if carried:
                        written = ('carried:%d:%s' % (num, sha) in state
                                   # Anybody can write such a line in a public repository.
                                   or any((c['body'] or '').startswith('<!-- pr-shepherd:carried:%s -->' % sha)
                                          and c.get('authorAssociation') in APPROVERS and c['lastEditedAt'] is None
                                          for c in pr['comments']['nodes']))
                        detail = 'approved head %s carried to %s (table merge of main %s); green and mergeable' % (
                            short(approved_sha), short(sha), short(carried))
                        why = 'carried:%s:%s:%d' % (approved_sha, carried, written)
                    out('PR', num, 'ENQUEUED', detail, 'approve:' + ('hold' if held else 'free'), sha, why, '0')
                continue
            elif not held and now - max(approved_at, epoch(commit['committedDate'])) >= 3 * unqueued_after:
                # One with hold has the quiet timer below.
                note('waiting', 'approved, but still waiting after an hour: checks are missing or running, or mergeability is unknown')
        # Held/draft PRs still take their usual HELD, READY and quiet-wake paths.
        if not held and not pr['isDraft'] and (managed or removed_before) and needs_label not in labels:
            # The watch's own triage is skipped from here on.
            if red_why:
                out('RED', num, sha, red_why, red_legs, red_only_if_limit)
            continue

    # "hold" pauses the watch, so a held pull request is said here even when it is watched.
    if red_why and (pr['isDraft'] or held or not watched):
        out('RED', num, sha, red_why, red_legs, red_only_if_limit)

    # A trusted start after this hold and the last return to draft still counts
    # as live until the reviewer approves the current head.
    live_review_at = 0
    # A carried approval is the approval of this head.
    approved_here = bool(carried) or bool(valid_record and approved_sha == sha.lower())
    held_since = max((epoch(h['createdAt']) for h in pr['labelled']['nodes'] if h['label']['name'] == hold_label), default=0)
    if (hold_on and not approved_here and trusted_at >= max(held_since, drafted_at)
            and (not valid_record or trusted_at > approved_at)):
        live_review_at = trusted_at

    # For the head-change wake a review is over sooner: any comment after its start
    # (a verdict, a decline) or the review wait without a new start ends it. A head
    # that the approval already names needs no new review.
    reviewing = (live_review_at and now - live_review_at < max(quiet_after, review_quiet)
                 and not any(epoch(c['createdAt']) > live_review_at for c in pr['comments']['nodes']))

    # A held pull request, draft or not, is its holder's (#6178). Report a conflict
    # at once, or a new head that no live review or approval covers.
    if hold_on:
        if conflicting:
            key = 'held:%d:%s' % (num, sha)
            if key not in state:
                out('REC', key)
                out('PR', num, 'HELD', 'conflicts with main; the holder refreshes (head %s, notify its reviewer now)' % short(sha),
                    'none', sha, '', '0')
            # A conflicted held draft ends here: below it would count as a red draft,
            # whose quiet timer is its builder's.
            if pr['isDraft']:
                continue
        elif not (reviewing or approved_here) and held_before and held_before != sha and 'held-head:%d:%s' % (num, sha) not in state:
            why = 'held head changed %s -> %s, notify reviewer and review again' % (short(held_before), short(sha))
            out('PR', num, 'WAITING', why, 'wake:held-head', sha, why, '0')

    if pr['isDraft']:
        branch = pr.get('headRefName') or ''
        def refusal():
            # Why the watcher must not touch this draft: the answer is said once, for a conflict.
            if os.environ['SHEPHERD_REPO'] != 'Majik-Gaming/majik':
                return 'not the engine repository'
            if pr['isCrossRepository']:
                return 'from a fork'
            if pr['baseRefName'] != 'main':
                return 'not based on main'
            if (not re.fullmatch(r'[A-Za-z0-9._/-]{1,200}', branch) or branch[0] in '-/.' or '//' in branch
                    or '..' in branch or branch.endswith(('/', '.', '.lock'))):
                return 'its branch name is not one the refresh pushes to'
            if not re.fullmatch(r'[0-9a-f]{40}', sha) or not re.fullmatch(r'[0-9a-f]{40}', main_oid):
                return 'its head or the main commit is unknown'
            if not complete_labels:
                return 'its labels were not all read'
            if auto:
                return 'auto-merge is set'
            if queue is not None:
                return 'it has a merge queue entry'
            if reviewed:
                return 'a review is live'
            if review_unknown:
                return 'its older comments might hold a review start'
            return ''
        # What the shell needs of every draft: its head, branch, main commit, whether the
        # refresh may go on (go: the head stood 180 s; wait; no, and why) and when the head was
        # first seen. A draft that is not here, or no, loses the preparation made for it.
        if not conflicting or hold_on or needs_label in labels:
            out('DRAFT', num, sha, branch, main_oid, 'no',
                'held' if hold_on else 'needs-agent' if needs_label in labels else 'unknown' if mergeability_unknown else 'mergeable')
        else:
            why = refusal()
            if why:
                out('DRAFT', num, sha, branch, main_oid, 'no', why)
                if 'draft-excluded:%d:%s' % (num, sha) not in state:
                    text = 'draft conflicts with main and the watcher does not refresh it (%s): its builder resolves (head %s, built by %s)' % (
                        why, short(sha), built_by(pr))
                    out('PR', num, 'DRAFT-CONFLICT', text, 'wake:draft-excluded', sha, text, '0')
            else:
                out('DRAFT', num, sha, branch, main_oid, 'go' if now - first_seen >= draft_quiet else 'wait', built_by(pr), str(first_seen))
                out('PR', num, 'DRAFT-CONFLICT', '(conflicts with main; the watcher refreshes it once its head has stood %d s)' % draft_quiet,
                    'none', sha, '', '0')
            continue

    # Time both agent labels before deciding whether to act on the pull request;
    # and a draft that is red or in conflict, which is its builder's (#203).
    agent_label = needs_label if needs_label in labels else hold_label if held else None
    red_draft = (complete_labels and agent_label is None and pr['isDraft'] and not working
                 and (conflicting or any(judge(n)[2] for n in nodes)))
    verdict = check_verdict if pr['isDraft'] and agent_label is None and mergeable else ''
    if red_draft and verdict != 'contract':
        agent_label = 'red draft'
    needs_key = 'needs:%d:%s' % (num, sha)
    since = max(state.get(needs_key, [0]))
    timing = since > max(state.get('cleared:%d:%s' % (num, sha), [0]))
    if agent_label is None:
        # A draft's conflict may still be there when GitHub has no answer yet.
        if complete_labels and timing and not (pr['isDraft'] and mergeability_unknown):
            out('REC', 'cleared:%d:%s' % (num, sha))
    elif (red_draft or not pr['isDraft']) and (queue is None or str(queue['state']).upper() == 'UNMERGEABLE'):
        if not timing:
            since = now
            out('REC', needs_key)
        # Once approved, time the held head itself. Later comments do not reset
        # this timer, and an old inactivity wake does not consume this one.
        if agent_label == hold_label and approved_here and commit and commit['oid'] == sha:
            committed_at = epoch(commit['committedDate'])
            changed_at = max((epoch(e['createdAt']) for e in pr['changes']['nodes']), default=0)
            if carried or (approved_at >= committed_at and approved_at > changed_at):
                # From the watcher's own enqueue too: the hold it is taking off is not idle.
                # And a head enqueued before is timed: out of the queue and held, nothing lands it.
                idle = now - max(approved_at, held_since, epoch(commit.get('pushedDate') or commit['committedDate']),
                                 *state.get('enqueued:%d:%s' % (num, sha), []))
                if (idle >= max(quiet_after, APPROVED_HOLD_WAIT)
                        and 'quiet-approved:%d:%s' % (num, sha) not in state):
                    reason = 'hold, approved head %s still waiting to land after %d min' % (short(sha), idle // 60)
                    out('PR', num, 'NEEDS-AGENT', reason, 'wake:quiet-approved', sha, reason, '0')
                continue
        # A review that started while this was held is activity of its own, and takes longer
        # than a stalled agent does: 120 minutes, never less than --quiet-after.
        live = live_review_at if agent_label == hold_label else 0
        wait = max(quiet_after, review_quiet) if live else quiet_after
        last_activity = max([since, live] + [epoch(c['updatedAt']) for c in pr['comments']['nodes']])
        idle = now - last_activity
        # Agent labels here were seen in this poll. Their inactivity alert is read-only.
        if idle >= wait and 'quiet:%d:%s' % (num, sha) not in state:
            if agent_label == hold_label and os.environ.get('SHEPHERD_DRY') != '1':
                # A wake that is due is said on the next pass if it is still due: a review
                # start posted since this snapshot was read cancels it.
                due_key = 'quiet-due:%d:%s' % (num, sha)
                if max(state.get(due_key, [0])) <= last_activity:
                    out('REC', due_key)
                    continue
            reason = '%s, no activity for %d min' % (agent_label, idle // 60)
            word = 'DRAFT-RED' if red_draft else 'NEEDS-AGENT'
            out('PR', num, word, reason + ' (no new commit or comment: check its agent, which may still be at work)',
                'wake:quiet', sha, reason, '1' if auto else '0')
            continue

    if not complete_labels:
        if not approval_needs_labels and 'review-labels-unknown:%d:%s' % (num, sha) not in state:
            waiting = ('green; read all labels before assigning a reviewer (some labels were not read)'
                       if check_verdict == 'ready' else 'read all labels before taking action (some labels were not read)')
            out('PR', num, 'WAITING', waiting, 'wake:review-labels-unknown', sha, waiting, '0')
        continue

    # A green pull request out of draft that nobody has started a review on, once per
    # head (#204). A "hold" (put on when it was marked ready) or a review start
    # comment says a reviewer is on it.
    if (not pr['isDraft'] and not held and not reviewed
            and not auto and queue is None and not events
            and not labels & {needs_label, watch_label} and mergeable
            and check_verdict == 'ready'
            and now - max(epoch(commit['committedDate']), epoch(pr['updatedAt'])) >= grace):
        # Subsequent passes still leave the pull request to the review handoff.
        if 'ready:%d:%s' % (num, sha) in state:
            continue
        why = 'green, out of draft, no reviewer: start one (%s)' % short(sha)
        ready(pr, num, sha, why, auto, review_unknown)
        continue

    if held:
        continue

    if not working and verdict in ('ready', 'contract') and '%s:%d:%s' % (verdict, num, sha) not in state:
        if verdict == 'ready':
            if not reviewed:
                why = 'draft is green: ready for review (%s)' % short(sha)
                ready(pr, num, sha, why, auto, review_unknown)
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
            ahead = (queue.get('position') or 1) > 1 and mergeable
            if needs_label in labels:
                result('NEEDS-AGENT', '(labelled %s, an agent has it)' % needs_label)
            elif done('unmergeable'):
                result('UNMERGEABLE', '(reported for %s)' % short(sha))
            elif waited < unmergeable_after:
                result('UNMERGEABLE', '(queue entry UNMERGEABLE, first seen %d s ago)' % waited)
            elif mergeability_unknown:
                result('UNMERGEABLE', '(waiting for GitHub to compute mergeability with main)')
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
    if mergeability_unknown:
        if watched:
            result('WAITING', '(waiting for GitHub to compute mergeability with main)')
        continue

    contexts = {}
    for node in nodes:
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
    names = listed(failed)

    green = (not failed and not running and not queue and not auto
             and required.get('build-test', ('', '', ''))[2] == 'SUCCESS'
             and required.get('dco', ('', '', ''))[2] in ('SUCCESS', 'SKIPPED', 'NEUTRAL'))
    unqueued = mergeable and green and age >= unqueued_after

    if probe or (probe_named and unqueued):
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

for text in enqueues + lines:
    print(text)
PY
}

# ---- what GitHub refuses, and what is written to it -------------------------------

# What a refusal is is read from the response, never searched for in text anybody can
# write (#6162, #6170): a pull request title or a commit subject that says "rate limit"
# is not one. gh api -i puts each response's headers before its body ("[" before the
# first and "," between pages when slurped); an answer without headers is only its JSON.
# Arguments: now, the log of refusals, what was called, the resource it uses, whether it
# failed (1/0), the file of its stderr (or -), the file of its response (or -; the
# headers are taken out of it, and what the caller reads is JSON again), then files of
# text. Prints "REFUSED <seconds GitHub stated|-> <resource> <quota|short>" or
# "OK <points|-> <pages>". Nothing from a response reaches the output but those tokens.
read -r -d '' REFUSAL_CODE <<'PY' || true
import json, os, re, sys
from datetime import datetime, timezone

now, ratelog, what, resource, failed, stderr_path, response_path, *logs = sys.argv[1:]
now, failed = int(now), failed == '1'

MESSAGE = re.compile(r'\s*(API rate limit (already )?exceeded|You have exceeded a (secondary )?rate limit|You have triggered an abuse detection)', re.I)
# gh echoes server errors, including quoted user input. Match the actual
# diagnostic immediately after its prefix, not a substring later in the line.
OUR_LINE = re.compile(r'^(?:gh:\s*)?(?:GraphQL:\s*|HTTP(?:/\S+)? (?:403|429):?\s*)?'
                      r'(API rate limit (?:already )?exceeded|(?:You have exceeded a )?secondary rate limit|'
                      r'(?:You have triggered an )?abuse detection)\b', re.I)

def diagnostic(line):
    if line.startswith(('gh:', 'GraphQL:', 'HTTP ', 'HTTP/')):
        return OUR_LINE.match(line)

def read(path):
    if path == '-':
        return ''
    try:
        with open(path, encoding='utf-8', errors='replace') as f:
            return f.read()
    except OSError:
        return ''

def split(text):
    blocks, values, pos, size, decoder = [], [], 0, len(text), json.JSONDecoder()
    while pos < size:
        c = text[pos]
        if c in ' \t\r\n[],':
            pos += 1
        elif text.startswith('HTTP/', pos):
            end = text.find('\n', pos)
            end = size if end < 0 else end
            said = re.match(r'HTTP/\S+ (\d{3})', text[pos:end])
            status, headers, pos = (int(said.group(1)) if said else 0), {}, end + 1
            while pos < size:
                end = text.find('\n', pos)
                end = size if end < 0 else end
                line, pos = text[pos:end].rstrip('\r'), end + 1
                if not line:
                    break
                name, colon, value = line.partition(':')
                if colon:
                    headers[name.strip().lower()] = value.strip()
            blocks.append((status, headers))
        elif c == '{':
            try:
                value, pos = decoder.raw_decode(text, pos)
            except ValueError:
                return blocks, values, False
            values.append(value)
        else:
            return blocks, values, False
    return blocks, values, True

def errors_of(value):
    found = []
    if isinstance(value, dict):
        if isinstance(value.get('errors'), list):
            found += [e for e in value['errors'] if isinstance(e, dict)]
        if isinstance(value.get('message'), str):
            found.append({'message': value['message']})
    return found

def limits(error):
    return (error.get('type') == 'RATE_LIMIT' or error.get('code') == 'graphql_rate_limit'
            or bool(MESSAGE.match(str(error.get('message') or ''))))

# Keep only known fields and the fixed part of a diagnostic. Free-form
# messages and even gh stderr may contain identifiers or credentials.
def number(headers, key):
    value = headers.get(key, '')
    return value if re.fullmatch('[0-9]{1,20}', value) else '-'

def date_of(headers):
    from email.utils import parsedate_to_datetime
    value = headers.get('date', '')
    if ' GMT' in value:
        value = value.split(' GMT')[0] + ' GMT'
    try:
        return int(parsedate_to_datetime(value).timestamp())
    except (TypeError, ValueError, IndexError, OverflowError, OSError):
        return None

def stated(headers):
    # What GitHub says of when to come back: retry-after, else the reset of an
    # exhausted counter against the same response's Date header. None otherwise.
    after = headers.get('retry-after', '')
    if re.fullmatch('[0-9]+', after):
        return max(5, min(3660, int((after.lstrip('0') or '0')[:5])))
    reset, date = headers.get('x-ratelimit-reset', ''), date_of(headers)
    if headers.get('x-ratelimit-remaining') == '0' and re.fullmatch('[0-9]+', reset) and date is not None:
        return max(5, min(3660, int((reset.lstrip('0') or '0')[:16]) - date + 5))
    return None

text = read(response_path)
blocks, values, parsed = split(text)
if blocks and parsed and values and len(blocks) == len(values) and (
        not text.lstrip().startswith('[') or text.rstrip().endswith(']')):
    body = values if text.lstrip().startswith('[') or len(values) > 1 else values[0]
    with open(response_path, 'w', encoding='utf-8', newline='') as f:
        f.write(json.dumps(body))

error = next((e for v in values for e in errors_of(v) if limits(e)), None)
by_headers = failed and any(s in (403, 429) and ('retry-after' in h or h.get('x-ratelimit-remaining') == '0') for s, h in blocks)
sources = ([read(stderr_path)] if failed else []) + [read(p) for p in logs]
said = next((m for source in sources for line in source.splitlines() if (m := diagnostic(line))), None)

if not (error or by_headers or said):
    cost = []
    for v in values:
        try:
            cost.append(int(v['data']['rateLimit']['cost']))
        except (KeyError, TypeError, ValueError):
            pass
    last = blocks[-1][1] if blocks else {}
    print('OK', sum(cost) if cost else '-', len(blocks) or len(values),
          number(last, 'x-ratelimit-remaining'), number(last, 'x-ratelimit-reset'))
    sys.exit(0)

status, headers = blocks[-1] if blocks else ('-', {})
seconds = stated(headers)
quota = headers.get('x-ratelimit-remaining') == '0' and 'retry-after' not in headers and seconds is not None
named = headers.get('x-ratelimit-resource', '')
named = named if named in ('graphql', 'core') else resource
request = headers.get('x-github-request-id', '')
if not re.fullmatch(r'[0-9A-Fa-f:]{1,64}', request):
    request = '-'
err_type = (error or {}).get('type') or (error or {}).get('code')
if err_type not in ('RATE_LIMIT', 'graphql_rate_limit'):
    err_type = '-'
message = MESSAGE.match(str((error or {}).get('message') or '')) or said
try:
    stamp = datetime.fromtimestamp(now, timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')
    line = '%s %s http=%s limit=%s used=%s remaining=%s reset=%s resource=%s retry-after=%s request-id=%s type=%s message="%s"\n' % (
        stamp, what, status, *(number(headers, 'x-ratelimit-' + field) for field in ('limit', 'used', 'remaining', 'reset')),
        named, number(headers, 'retry-after'), request, err_type, message[1] if message else '-')
    if os.path.exists(ratelog) and os.path.getsize(ratelog) + len(line) > 1048576:
        os.replace(ratelog, ratelog + '.1')
    with open(ratelog, 'a', encoding='utf-8', newline='') as f:
        f.write(line)
except OSError:
    pass
print('REFUSED', '-' if seconds is None else seconds, named, 'quota' if quota else 'short')
PY

# refused <what> <resource> <failed 1|0> <stderr file|-> <response file|-> [<log file>...]
# — whether GitHub refused the call that just ran (0 when it did). Sets REFUSAL_WAIT
# (the seconds GitHub stated, or empty), REFUSAL_RESOURCE and REFUSAL_KIND (quota or
# short); when it did not, READ_COST and READ_PAGES (the points of the answer). Takes
# the headers out of the response file.
refused() {
    local verdict word
    REFUSAL_WAIT='' REFUSAL_RESOURCE=$2 REFUSAL_KIND=short READ_COST=- READ_PAGES=0 READ_LEFT=- READ_RESET=-
    verdict=$("$PYTHON" -I -c "$REFUSAL_CODE" "$(now)" "$LOGS/rate-limit.log" "$1" "$2" "$3" "$4" "$5" "${@:6}" 2>/dev/null) || return 1
    verdict=${verdict%$'\r'}
    if [[ $verdict == REFUSED\ * ]]; then
        read -r word REFUSAL_WAIT REFUSAL_RESOURCE REFUSAL_KIND <<<"$verdict"
        [[ $REFUSAL_WAIT != - ]] || REFUSAL_WAIT=''
        return 0
    fi
    read -r word READ_COST READ_PAGES READ_LEFT READ_RESET <<<"$verdict"
    return 1
}

# The second write of a two-write action goes in DIR/owed/<pr>-<hold|comment> first: a
# refusal or a kill between the two would leave the action half done, and the one that
# was done is never repeated. owe <kind> <pr> <comment kind|-> <head> <why> <auto>
owe() {
    [[ $DRY_RUN == 0 ]] || return 0
    mkdir -p "$DIR/owed" || return 0
    local file=$DIR/owed/$2-$1 guard=${snapshots[$2-$1]-}
    [[ -n $guard ]] || return 0
    printf '%s\n' "$3" "$4" "$(now)" "${5//[$'\r\n']/ }" "$6" "$guard" >"$file.new" && mv -f "$file.new" "$file"
}
owed_done() { rm -f "$DIR/owed/$1-$2"; }

# comment_body <kind> <head> <why> <auto> — the comment of a needs-agent label.
comment_body() {
    local body
    body="<!-- pr-shepherd:$1:$2 -->
**needs-agent**: $3 (head commit \`${2:0:7}\`)."
    if [[ $4 == 1 ]]; then
        body+=$'\n\nAuto-merge is still on. It does not queue this pull request while it is in this state.'
    fi
    body+=$'\n\n'"Added by \`tools/pr-shepherd.sh\`; it comments once for each head commit. Remove the label \`$NEEDS_LABEL\` when its agent has finished; the agent is timed while the label is on."
    printf '%s' "$body"
}

# Only after both reads succeeded. classify checks the saved snapshot and
# evidence that the first write succeeded before authorizing a second one.
replay_owed() {
    [[ $DRY_RUN == 0 ]] || return 0
    local tag why pr kind file sub sha text auto code
    while IFS=$'\x1f' read -r tag pr kind why; do
        [[ $tag == OWED ]] || continue
        ((STOP == 0)) || return 0
        file=$DIR/owed/$pr-$kind
        if [[ $why != - ]]; then
            rm -f "$file"
            say "dropped the owed $kind of #$pr unwritten ($why)"
            continue
        fi
        { read -r sub; read -r sha; read -r _; read -r text; read -r auto; } <"$file" || continue
        $SLEEP 1
        ((STOP == 0)) || return 0
        code=0
        if [[ $kind == hold ]]; then
            gh api -X DELETE -i "repos/$REPO/issues/$pr/labels/$HOLD_LABEL" </dev/null >"$RESP" 2>"$ERR" || code=$?
        else
            gh api -X POST -i "repos/$REPO/issues/$pr/comments" -f "body=$(comment_body "$sub" "$sha" "$text" "$auto")" </dev/null >"$RESP" 2>"$ERR" || code=$?
        fi
        if ((code == 0)); then
            rm -f "$file"
            say "wrote the owed $kind of #$pr"
        elif refused "owed-$kind" core 1 "$ERR" "$RESP"; then
            return 4
        elif grep -qE '^HTTP/[^ ]+ 404 |\(HTTP 404\)' "$RESP" "$ERR"; then
            rm -f "$file"
            say "dropped the owed $kind of #$pr (not found)"
        else
            rm -f "$file"
            say "the owed $kind of #$pr failed and is dropped: $(head -c 200 "$ERR" | tr '\r\n' '  ')"
            [[ $MODE != loop ]] || emit ERROR "could not complete the owed $kind of #$pr; check it manually"
        fi
    done <<<"$1"
    return 0
}

LABEL_READY=0
ensure_label() {
    [[ $LABEL_READY == 1 ]] && return 0
    gh label create "$NEEDS_LABEL" -R "$REPO" --color D93F0B \
        --description "An agent must look at this pull request (red check, unresolved conflict or CI that never started)" \
        </dev/null >/dev/null 2>"$ERR" || {
        refused label core 1 "$ERR" - && return 4
    }
    LABEL_READY=1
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
    ensure_label || return $?
    if ! gh api -X POST -i "repos/$REPO/issues/$pr/labels" -f "labels[]=$NEEDS_LABEL" </dev/null >"$RESP" 2>"$ERR"; then
        NOTE="could not label: $(head -c 200 "$ERR" | tr '\n' ' ')"
        refused label core 1 "$ERR" "$RESP" && return 4
        return 1
    fi
    WOKEN+=("$pr")
    state_put "labelled:${kind%%:*}:$pr:$sha"
    [[ $MODE != loop ]] || emit WAKE "$pr" "$why"
    state_put "needs:$pr:$sha"   # the quiet timer runs from the label
    # An agent has it now: what happens to it next is no refresh stopped half way.
    state_put "back:$pr:$sha"
    body=$(comment_body "${kind%%:*}" "$sha" "$why" "$auto")
    # The label is on: the comment is owed until it is written, whatever happens now.
    owe comment "$pr" "${kind%%:*}" "$sha" "$why" "$auto"
    $SLEEP 1
    if gh api -X POST -i "repos/$REPO/issues/$pr/comments" -f "body=$body" </dev/null >"$RESP" 2>"$ERR"; then
        owed_done "$pr" comment
        NOTE="labelled $NEEDS_LABEL and commented"
    else
        NOTE="labelled $NEEDS_LABEL; the comment failed: $(head -c 200 "$ERR" | tr '\n' ' ')"
        refused comment core 1 "$ERR" "$RESP" && return 4   # it stays owed
        owed_done "$pr" comment
    fi
    $SLEEP 1
}

read_job_log() {
    local path="repos/$REPO/actions/jobs/$1/logs"
    # gh before --allow-escape-sequences does not know the flag.
    gh api -X GET --allow-escape-sequences "$path" </dev/null >"$2" 2>"$ERR" ||
        gh api -X GET "$path" </dev/null >"$2" 2>"$ERR"
}

# time_limits <job id=name;...> — sets LIMIT_NOTE to what a RED event adds about
# the legs that a time limit ended ('' for none), LIMIT_UNREAD to 1 when an
# answer could not be read, and LIMITED to the number of legs that only a time
# limit ended. A leg whose log names a failed test is not a timeout: an xunit
# failure, an aborted or unfinished run (#6967), or a FAIL line of a shell, node
# or python suite. 4 when GitHub refused a call. A job's id is its check run's id.
TEST_FAILED_IN_LOG='Failed: *[1-9][0-9]*|\[FAIL\]|Test Run Aborted|Z +Failed [A-Za-z_][A-Za-z0-9_.+]*(\(.*\))? \[|Z +(FAIL[: ]|not ok [0-9]|✖ )|Z FAILED \(|Z ci-job-summary: (UNFINISHED-RUN|never finished:)'
time_limits() {
    local entries entry id name pattern messages log=$LOGS/limit-job.log limit=() tested=() unread=()
    LIMIT_NOTE='' LIMIT_UNREAD=0 LIMITED=0
    IFS=';' read -ra entries <<<"$1"
    for entry in "${entries[@]}"; do
        id=${entry%%=*} name=${entry#*=}
        if ! messages=$(gh api -X GET "repos/$REPO/check-runs/$id/annotations?per_page=100" --jq '.[].message' </dev/null 2>"$ERR"); then
            refused annotations core 1 "$ERR" - && return 4
            LIMIT_UNREAD=1
            continue
        fi
        pattern='^The job has exceeded the maximum execution time'
        [[ $name != 'bot-server-gate (guards-'* ]] || pattern='^guards-[[:alnum:]-]+ exceeded the build and test deadline'
        grep -qE "$pattern" <<<"$messages" || continue
        if ! read_job_log "$id" "$log"; then
            refused job-log core 1 "$ERR" - && return 4
            unread+=("$name")
        elif [[ ! -s $log ]] || { [[ -n ${LOG_END-} ]] && ! grep -aqE "$LOG_END" "$log"; }; then
            unread+=("$name")
        elif sed $'s/\x1b\\[[0-9;]*m//g; s/\r$//' "$log" | grep -E "$TEST_FAILED_IN_LOG" >/dev/null; then
            tested+=("$name")
        else
            limit+=("$name")
        fi
    done
    rm -f "$log"
    LIMITED=${#limit[@]}
    ((${#unread[@]} == 0)) || LIMIT_UNREAD=1
    local IFS=,
    ((${#limit[@]} == 0)) || { name=${limit[*]}; LIMIT_NOTE+="; time limit, no test failed: ${name//,/, }"; }
    ((${#tested[@]} == 0)) || { name=${tested[*]}; LIMIT_NOTE+="; a test failed before the time limit: ${name//,/, }"; }
    ((${#unread[@]} == 0)) || { name=${unread[*]}; LIMIT_NOTE+="; time limit, log not read: ${name//,/, }"; }
}

# retry_runner_losses <PR> <head> <run> <candidate jobs> — 0 if handled, 1 if
# ordinary red triage should proceed, 4 on rate limit. Only the latest, complete
# job list may authorize a retry. An unchanged check ID is the same observation.
retry_runner_losses() {
    local pr=$1 head=$2 run=$3 jobs decision id identity name conclusion failed_step entry
    local log="$LOGS/runner-job.log" repeated=${runner_seen_run[$3]:-0} handled=1
    local -A conclusions=() steps=()
    local candidates
    candidates=$("$PYTHON" -I -c '
import json, sys
sys.stdout.reconfigure(newline="\n")
for fields in json.loads(sys.argv[1]):
    print(*fields, sep="\t")
' "$4") || return 1
    # Counted before the reads, so that a list that cannot be read ends too.
    while IFS=$'\t' read -r id identity name; do
        [[ -z $id ]] || state_put "runner-read:$id"
    done <<<"$candidates"
    if ! jobs=$(gh api -X GET "repos/$REPO/actions/runs/$run/jobs?per_page=100" --jq '
        if .total_count != (.jobs | length) or any(.jobs[]; .status != "completed") then empty
        else .jobs[] | select(.conclusion == "failure" or .conclusion == "cancelled")
        | [.id, .conclusion, (any(.steps[]?; .conclusion == "failure"))] | @tsv end' </dev/null 2>"$ERR"); then
        refused runner-jobs core 1 "$ERR" - && return 4
        return 1
    fi
    while IFS=$'\t' read -r id conclusion failed_step; do
        [[ $id =~ ^[0-9]+$ ]] || continue
        conclusions[$id]=$conclusion steps[$id]=${failed_step%$'\r'}
    done <<<"$jobs"
    local -a lost=() keys=() names=()
    while IFS=$'\t' read -r id identity name; do
        [[ $id && ${conclusions[$id]-} ]] || continue
        if ! read_job_log "$id" "$log"; then
            refused runner-log core 1 "$ERR" - && return 4
            continue
        fi
        [[ -s $log ]] || continue
        if runner_was_lost "$id" "${conclusions[$id]}" "${steps[$id]}" "$name" "$log"; then
            name=$(job_said "$name")
            local key="$pr:$head:$identity"
            if grep -q "^runner-retried:$key " "$STATE" 2>/dev/null; then
                state_put "runner-spent:$id"
                runner_needs_agent "runner-repeated:$key" "$pr" "$name lost its machine again"
                handled=0 repeated=1
            else
                lost+=("$id") keys+=("$key") names+=("$name")
            fi
        else
            decision=$?
            ((decision != 4)) || return 4
            [[ $decision != 1 ]] || state_put "runner-checked:$id"
        fi
    done <<<"$candidates"
    rm -f "$log"
    ((${#lost[@]})) || return "$handled"
    # A run with a second loss may still have a first loss in another job.
    # Retrying all failed jobs then would also restart the exhausted job.
    local endpoint="runs/$run/rerun-failed-jobs" i
    if ((repeated)); then
        endpoint="jobs/${lost[0]}/rerun"
        lost=("${lost[0]}") keys=("${keys[0]}") names=("${names[0]}")
    fi
    if [[ $DRY_RUN == 1 ]]; then
        for name in "${names[@]}"; do echo "$pr RERUN $name lost its machine (would retry)"; done
        return 0
    fi
    # Reserve the retry before calling GitHub, so a crash or a lost response
    # cannot cause a second write for the same head and job.
    for i in "${!lost[@]}"; do
        state_put "runner-retried:${keys[i]}"
        state_put "runner-loss:${lost[i]}"
    done
    if gh api -X POST -i "repos/$REPO/actions/$endpoint" </dev/null >"$RESP" 2>"$ERR"; then
        for name in "${names[@]}"; do
            if [[ $MODE == loop ]]; then
                emit RERUN "$pr" "$name lost its machine"
            else
                echo "$pr RERUN $name lost its machine"
            fi
        done
    else
        for i in "${!names[@]}"; do
            runner_needs_agent "runner-retry-failed:${keys[i]}" "$pr" "${names[i]} lost its machine; GitHub did not confirm the retry"
            state_put "runner-silent:${keys[i]}"   # nothing to wait for
        done
        refused runner-retry core 1 "$ERR" "$RESP" && return 4
    fi
    return 0
}

# job_said <job name> — the guards leg has its own name inside the matrix job name.
job_said() {
    local name=$1
    if [[ $name == 'bot-server-gate (guards-'*')' ]]; then
        name=${name#'bot-server-gate ('}
        name=${name%)}
    fi
    echo "$name"
}

runner_was_lost() {
    local id=$1 conclusion=$2 failed_step=$3 name=$4 log=$5 messages
    local deadline='The job has exceeded the maximum execution time|guards-[[:alnum:]-]+ exceeded the build and test deadline'
    local text
    # A step's own script is echoed above its output, in a "Run" group, and may hold
    # the very words looked for (the guards leg names its deadline there).
    text=$(sed -e '/##\[group\]Run /,/##\[endgroup\]/d' -e $'s/\x1b\\[[0-9;]*m//g; s/\r$//' "$log")
    if grep -aEq "$TEST_FAILED_IN_LOG|$deadline" <<<"$text"; then return 1; fi
    if [[ $conclusion == cancelled || $name == 'bot-server-gate (guards-'* ]]; then
        if ! messages=$(gh api -X GET "repos/$REPO/check-runs/$id/annotations?per_page=100" --jq '.[].message' </dev/null 2>"$ERR"); then
            refused runner-annotations core 1 "$ERR" - && return 4
            return 2
        fi
        if grep -Eq "^($deadline)" <<<"$messages"; then return 1; fi
    fi
    grep -aEq '^([^[:space:]]+ +)?(##\[error\])?The runner has received a shutdown signal\.' <<<"$text" ||
        [[ $conclusion == failure && $failed_step == false ]]
}

runner_needs_agent() {
    local key=$1 pr=$2 reason=$3
    grep -q "^$key " "$STATE" 2>/dev/null && return 0
    state_put "$key"
    WOKEN+=("$pr ($reason)")
    [[ $MODE != loop ]] || emit_once "$key" WAKE "$pr" "NEEDS-AGENT: $reason"
    echo "$pr NEEDS-AGENT $reason"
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
    if refused refresh github 0 - - "$LOGS/refresh-$pr.log" "$refresh_tmp/pr-refresh-logs"/*.log; then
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
            [[ -z ${partial_labels[$pr]-} ]] || continue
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


# ---- drafts: the watcher brings a conflicted draft up to date (#6178) -------------------

# A draft that conflicts with main and is the watcher's (classify: DRAFT go) is merged
# with main in two steps by pr-refresh.sh, so that the poll never waits for a build:
# --prepare in a child process of its own, one at a time, and --publish on a later pass
# that has read the draft again. DIR/drafting/<PR> is the marker of a job (job name,
# head, branch, main commit, start time, then the child's process id); the result is
# DIR/jobs/<job>/result. Nothing is written to GitHub, and a draft is never marked
# ready, labelled, enqueued or force-pushed.

# clip <text> — one line, no control character, cut short.
clip() { local t=${1//[[:cntrl:]]/?}; printf '%s' "${t:0:${2:-300}}"; }

# draft_say <PR> <text> — a REFRESH line: informational, nothing for the session to do.
draft_say() {
    if [[ $MODE == loop ]]; then emit REFRESH "$1" "$2"; else echo "REFRESH $1 $2"; fi
}

# draft_spent <PR> <head> — the head was woken for or refreshed: it is not prepared
# again, whatever main does, so nothing is pending for it.
draft_spent() {
    grep -qF "draft-wake:$1:$2:main-tip " "$STATE" 2>/dev/null ||
        grep -qF "draft-published:$1:$2 " "$STATE" 2>/dev/null
}

# name_files <list> — the conflicting files of a WAKE: whole names only, about 1000
# characters of them, then how many more there are.
name_files() {
    local files=() file text='' named=0
    read -r -a files <<<"$(clip "$1" 100000)"
    for file in "${files[@]}"; do
        ((named == 0 || ${#text} + ${#file} < 1000)) || break
        text+="${text:+ }$file"
        named=$((named + 1))
    done
    ((named == ${#files[@]})) || text+=" and $((${#files[@]} - named)) more"
    printf '%s' "$text"
}

# draft_wake <PR> <head> <text> — the builder is woken once for each head (state:
# draft-wake:<PR>:<head>:main-tip, which survives a restart); never a label or a comment.
# Reassess heads woken by older versions, which could have checked a stale base.
draft_wake() {
    local pr=$1 sha=$2 text=$3
    state_put "draft-wake:$pr:$sha:main-tip"
    WOKEN+=("$pr ($text)")
    if [[ $MODE == loop ]]; then emit WAKE "$pr" "$text"; fi
}

# first_publish_note — said until a refresh of a draft was pushed once: nothing has
# gone through the publish guard to GitHub before.
first_publish_note() {
    grep -q '^draft-published:' "$STATE" 2>/dev/null ||
        printf ' (the first refresh through the publish guard: watch it, record the outcome on Majik-Gaming/majik#6178)'
}

# draft_after <PR> <head> <main> <why> <said> — a preparation that pushed nothing and may be
# made again: said, or, at the last try, the builder's from here on (a head woken for is
# not prepared again, so this is what ends the tries).
draft_after() {
    local tries last
    read -r tries last <<<"$(draft_tries "$1" "$2" "$3")"
    if ((tries >= DRAFT_TRIES)); then
        draft_wake "$1" "$2" "draft refresh failed $tries times ($4): its builder refreshes it (head ${2:0:7})"
    else
        draft_say "$1" "$5 (head ${2:0:7}, try $tries of $DRAFT_TRIES)"
    fi
}

# draft_tries <PR> <head> <main> — "<count> <time of the last>" of the prepares of that pair,
# less the ones given back after interruption, refusal or a main advance.
draft_tries() {
    awk -v t="dtry:$1:$2:$3" -v r="dresume:$1:$2:$3" '$1 == t { n++; if ($2 > last) last = $2 } $1 == r { n-- }
        END { if (n < 0) n = 0; print n + 0, last + 0 }' "$STATE" 2>/dev/null || echo "0 0"
}

# drop_job <job> — --discard, which removes the ref, the result and any worktree.
drop_job() {
    "$REFRESH" --jobs-dir "$DIR/jobs" --discard "$1" >/dev/null 2>>"$LOGS/draft-discard.log" </dev/null || true
}

# read_job_result <file> — JR_<key> from the result of a job; 1 unless it holds every key once.
# shellcheck disable=SC2034  # every key of the format is read; the watcher does not use them all
read_job_result() {
    local line key value seen=' ' count=0
    JR_version='' JR_job='' JR_pr='' JR_branch='' JR_head='' JR_main='' JR_time='' JR_outcome='' JR_kind='' JR_reason='' JR_candidate='' JR_files='' JR_what=''
    [[ -f $1 ]] || return 1
    while IFS= read -r line || [[ -n $line ]]; do
        line=${line%$'\r'}
        [[ $line == *$'\t'* ]] || return 1
        key=${line%%$'\t'*} value=${line#*$'\t'}
        [[ -n $value && $seen != *" $key "* ]] || return 1
        seen+="$key "
        count=$((count + 1))
        case $key in
            version | job | pr | branch | head | main | time | outcome | kind | reason | candidate | files | what) printf -v "JR_$key" '%s' "$value" ;;
            *) return 1 ;;
        esac
    done <"$1"
    ((count == 13)) && [[ $JR_version == 1 ]]
}

# draft_marker <marker> — sets D_PR D_JOB D_SHA D_BRANCH D_BASE D_STARTED D_CHILD.
# shellcheck disable=SC2034  # D_STARTED is for a person who reads the marker
draft_marker() {
    D_PR=${1##*/} D_JOB='' D_SHA='' D_BRANCH='' D_BASE='' D_STARTED='' D_CHILD=''
    { read -r D_JOB; read -r D_SHA; read -r D_BRANCH; read -r D_BASE; read -r D_STARTED; read -r D_CHILD; } <"$1"
    D_CHILD=${D_CHILD%$'\r'}
}

draft_child_alive() { alive "$1" pr-shepherd || alive "$1" "${REFRESH##*/}"; }

# Record the supervisor before it starts Git or a build. A restart can see it
# even if the original loop died waiting for a push.
draft_launch() {
    local operation=$1 pr=$2 job=$3 branch=$4 sha=$5 base=$6 timeout output marker tmp command_tmp action
    shift 6
    output=$LOGS/draft-$pr
    marker=$DIR/drafting/$pr
    tmp=$output.marker
    command_tmp=$output
    if [[ $operation == prepare ]]; then
        timeout=$DRAFT_TIMEOUT
        action=preparation
    else
        timeout=$DRAFT_PUBLISH_TIMEOUT
        action=publish
        command_tmp+=/publish
        output+=.publish
    fi
    mkdir -p "$command_tmp" || return 1
    rm -f "$command_tmp/pr-refresh-logs/"*.log
    TMPDIR="$command_tmp" PR_REFRESH_EXPECT_ORIGIN=$REPO run_recorded "$marker" \
        "$PYTHON" -I "$SCRIPT_DIR/pr-shepherd-worker.py" "$timeout" "$action" "$BASH" "$REFRESH" \
        --jobs-dir "$DIR/jobs" "--$operation" "$job" "$pr" "$branch" "$sha" "$@" \
        >"$output.out" 2>"$output.log" </dev/null &
    D_CHILD=$!
    printf '%s\n' "$job" "$sha" "$branch" "$base" "$(now)" "$D_CHILD" >"$tmp" &&
        mv -f "$tmp" "$marker"
}

# draft_still <PR> <head> <branch> — whether the pass that has just read GitHub still has
# that draft conflicting, with that head and branch, as the watcher's to refresh (it
# may have waited a long time, or still be within its 180 s). Sets D_NOW_BASE.
draft_still() {
    local record=${DRAFTS[$1]-} sha branch base status
    D_NOW_BASE=''
    [[ -n $record ]] || return 1
    IFS=$'\x1f' read -r sha branch base status _ <<<"$record"
    [[ $sha == "$2" && $branch == "$3" && ( $status == go || $status == wait ) ]] || return 1
    D_NOW_BASE=$base
}

draft_published() {
    local pr=$1 sha=$2 cand=$3 note
    note=$(first_publish_note)
    state_put "draft-published:$pr:$sha"
    draft_say "$pr" "draft refreshed ${sha:0:7} -> ${cand:0:7}, waiting for CI$note"
}

# draft_finish <marker> — a job whose child has ended: act on its result. 0, or 4 when
# GitHub refused the push.
draft_finish() {
    local marker=$1 pr job sha branch base out line word detail tmp cand what tries last builder lost valid=0
    draft_marker "$marker"
    pr=$D_PR job=$D_JOB sha=$D_SHA branch=$D_BRANCH base=$D_BASE
    tmp=$LOGS/draft-$pr
    local result=$DIR/jobs/$job/result
    if read_job_result "$result" && [[ $JR_job == "$job" && $JR_pr == "$pr" && $JR_branch == "$branch" && $JR_head == "$sha" && $JR_main == "$base" ]]; then
        valid=1
    fi
    # Git may have accepted the push before this loop could record it. The
    # worker's result or a later snapshot can confirm it without another push.
    if ((valid)) && [[ ($JR_outcome == prepared || $JR_outcome == published) &&
            $JR_candidate =~ ^[0-9a-f]{40}$ ]] && (( $(state_last "dpub:$pr:$sha") > 0 )); then
        local current_head current_branch
        IFS=$'\x1f' read -r current_head current_branch _ <<<"${DRAFTS[$pr]-}"
        if [[ $JR_outcome == published || ($current_head == "$JR_candidate" && $current_branch == "$branch") ]]; then
            draft_published "$pr" "$sha" "$JR_candidate"
            drop_job "$job"
            rm -f "$marker"
            return 0
        fi
    fi
    if ! draft_still "$pr" "$sha" "$branch"; then
        drop_job "$job"
        rm -f "$marker"
        draft_say "$pr" "draft refresh discarded: the draft changed while it was prepared (head ${sha:0:7}, main ${base:0:7})"
        return 0
    fi
    if ((valid)) && [[ $JR_outcome != prepared && $D_NOW_BASE != "$base" ]]; then
        state_put "dresume:$pr:$sha:$base"
        drop_job "$job"
        rm -f "$marker"
        draft_say "$pr" "draft refresh discarded: main changed while its conflict was checked (head ${sha:0:7})"
        return 0
    fi
    # An unreadable result, or none (the child was killed): nothing to publish, and the
    # try is given back.
    if ((valid == 0)); then
        if grep -Fxq "SKIPPED $pr (origin does not match the repository of the pull request)" "$tmp.out"; then
            drop_job "$job"
            rm -f "$marker"
            draft_wake "$pr" "$sha" "draft refresh refused: origin does not match the repository of the pull request (head ${sha:0:7})"
            return 0
        fi
        # A preparation that dies every time (not one that was stopped now and then) is told.
        # Counted for the head, whatever main it merged: a newer main does not excuse it.
        lost=$(grep -cE "^dlost:$pr:${sha}[: ]" "$STATE" 2>/dev/null)
        state_put "dresume:$pr:$sha:$base"
        state_put "dlost:$pr:$sha"
        drop_job "$job"
        rm -f "$marker"
        if ((${lost:-0} + 1 >= DRAFT_TRIES)); then
            draft_wake "$pr" "$sha" "draft refresh ended without a result $((lost + 1)) times: its builder refreshes it (head ${sha:0:7})"
        else
            draft_say "$pr" "draft refresh discarded: the preparation ended without a usable result (head ${sha:0:7})"
        fi
        return 0
    fi
    case $JR_outcome in
        prepared)
            # Publish attempts count against the head unless GitHub refuses the request
            # outright or the guard rejects a candidate because main moved.
            read -r tries last <<<"$(awk -v t="dpub:$pr:$sha" -v r="dpubr:$pr:$sha" '$1 == t { n++; if ($2 > last) last = $2 } $1 == r { n-- }
                END { if (n < 0) n = 0; print n + 0, last + 0 }' "$STATE" 2>/dev/null)"
            if ((tries >= DRAFT_TRIES)); then
                drop_job "$job"
                rm -f "$marker"
                draft_wake "$pr" "$sha" "draft refresh could not be pushed $tries times (head ${sha:0:7}): its builder refreshes it"
                return 0
            fi
            ((tries == 0 || $(now) - last >= RETRY_AFTER)) || return 0
            ((STOP == 0)) || return 0
            state_put "dpub:$pr:$sha"
            draft_launch publish "$pr" "$job" "$branch" "$sha" "$base" "$D_NOW_BASE" || return 0
            await "$D_CHILD" || true
            out=$(<"$tmp.publish.out")
            out=${out//$'\r'/}
            if refused publish github 0 - - "$tmp.publish.log" "$tmp/publish/pr-refresh-logs"/*.log; then
                # Kept as it is, published on the pass after the pause: the try is given back.
                state_put "dpubr:$pr:$sha"
                return 4
            fi
            line=$(grep -E "^(REFRESHED|REGENERATED|SKIPPED|NEEDS-AGENT) $pr( |\$)" <<<"$out" | head -1)
            word=${line%% *}
            detail=${line#"$word $pr"}
            detail=$(clip "${detail# }")
            case $word in
                REFRESHED | REGENERATED)
                    cand=${detail#*published }
                    cand=${cand%%[ )]*}
                    draft_published "$pr" "$sha" "$cand"
                    drop_job "$job"
                    rm -f "$marker"
                    ;;
                SKIPPED)
                    if [[ $detail == '(main moved:'* ]]; then
                        # The guard rejected an old candidate before any push. Prepare on the new tip.
                        state_put "dpubr:$pr:$sha"
                        drop_job "$job"
                        rm -f "$marker"
                        draft_say "$pr" "draft refresh refused: $detail$(first_publish_note)"
                    elif [[ $detail == *"push refused"* ]]; then
                        # The candidate is kept; the next pass (RETRY_AFTER later) pushes it again.
                        draft_say "$pr" "draft refresh refused: the push was refused, tried again in $((RETRY_AFTER / 60)) min (head ${sha:0:7}, try $((tries + 1)) of $DRAFT_TRIES)$(first_publish_note)"
                    else
                        drop_job "$job"
                        rm -f "$marker"
                        draft_after "$pr" "$sha" "$base" "refused: $detail" "draft refresh refused: $detail$(first_publish_note)"
                    fi
                    ;;
                '')
                    # A stopped transport may already have updated the remote.
                    # Keep the candidate for comparison with the next read.
                    draft_say "$pr" "draft publish returned no result: checking the next snapshot (head ${sha:0:7})"
                    ;;
                *)
                    drop_job "$job"
                    rm -f "$marker"
                    draft_after "$pr" "$sha" "$base" "not published: ${line:-no answer}" "draft refresh discarded: pr-refresh did not publish it (${line:-no answer})"
                    ;;
            esac
            ;;
        conflict)
            drop_job "$job"
            rm -f "$marker"
            if [[ $JR_reason == source || $JR_reason == rows || $JR_reason == unresolved ]]; then
                what=$(name_files "$JR_what")
                IFS=$'\x1f' read -r _ _ _ _ builder _ <<<"${DRAFTS[$pr]}"
                draft_wake "$pr" "$sha" "draft conflicts with main in $what: its builder resolves (head ${sha:0:7}, built by $builder)"
            else
                what=$(clip "$JR_what")
                draft_wake "$pr" "$sha" "draft regeneration failed or cannot be done by the watcher ($JR_reason: $what), its builder investigates (head ${sha:0:7})"
            fi
            ;;
        current)
            # GitHub says it conflicts and git says it holds main: the next read settles it.
            drop_job "$job"
            rm -f "$marker"
            draft_after "$pr" "$sha" "$base" "the branch already holds main, and GitHub reports a conflict" "draft refresh discarded: the branch already holds main"
            ;;
        *)
            # failed or stale: a transient failure is tried again, a few times.
            drop_job "$job"
            rm -f "$marker"
            if refused prepare github 0 - - "$tmp.log" "$tmp/pr-refresh-logs"/*.log; then
                state_put "dresume:$pr:$sha:$base"
                return 4
            fi
            what=$(clip "$JR_what")
            draft_after "$pr" "$sha" "$base" "$what" "draft refresh discarded: $JR_outcome ($what), tried again later"
            ;;
    esac
    return 0
}

# draft_start <PR> — the one preparation this pass starts.
draft_start() {
    local pr=$1 sha branch base _status builder first job
    IFS=$'\x1f' read -r sha branch base _status builder first <<<"${DRAFTS[$pr]}"
    job="d$pr-${sha:0:7}-${base:0:7}-$(now)"
    state_put "dtry:$pr:$sha:$base"
    state_put "dstart:$pr:$sha"
    mkdir -p "$DIR/jobs" || return 1
    draft_launch prepare "$pr" "$job" "$branch" "$sha" "$base" "$base" || return 1
    # A loop goes on polling while the child works; --once has nothing to poll for.
    if [[ $MODE != loop ]]; then await "$D_CHILD" || true; fi
}

# drafts_step — after both reads of a pass worked: finish the job that ended, and start at
# most one. Sets nothing for the caller but the events; 4 when GitHub refused a git call.
drafts_step() {
    local number sha branch base status first marker job code=0 pair tries last last_start in_flight=0
    # Numbers on the command line limit the pass to them (and the ones it tracks to their
    # merge); --wake-on-merge alone limits nothing.
    local scoped=0
    ((${#TARGETS[@]} == 0)) || scoped=1
    # The conflicts that are about to be dealt with, said once for each head and main.
    for number in $(printf '%s\n' "${!DRAFTS[@]}" | sort -n); do
        IFS=$'\x1f' read -r sha branch base status _ first <<<"${DRAFTS[$number]}"
        [[ $status == go || $status == wait ]] || continue
        ! draft_spent "$number" "$sha" || continue
        pair="dpend:$number:$sha:$base"
        if ! grep -qF "$pair " "$STATE" 2>/dev/null; then
            [[ $DRY_RUN == 1 ]] || state_put "$pair"
            if [[ $MODE == loop ]]; then emit_once "$pair" REFRESH "$number" "draft conflicts with main, pending ${sha:0:7} on ${base:0:7}"; fi
        fi
    done
    [[ $DRY_RUN == 0 ]] || return 0
    for marker in "$DIR"/drafting/*; do
        [[ -f $marker ]] || continue
        draft_marker "$marker"
        in_flight=1
        # What was named on the command line scopes the pass: other jobs are left alone.
        if ((scoped)); then
            local named=0 t
            for t in "${TARGETS[@]}" "${NAMED[@]}"; do [[ $t != "$D_PR" ]] || named=1; done
            ((named)) || continue
        fi
        if draft_child_alive "$D_CHILD"; then continue; fi
        draft_finish "$marker" || { code=$?; ((code == 4)) && return 4; }
    done
    # A job folder nothing records (a pass that was killed between the two) is dropped.
    for job in "$DIR"/jobs/*; do
        [[ -d $job ]] || continue
        local owned=0
        for marker in "$DIR"/drafting/*; do
            [[ -f $marker ]] || continue
            draft_marker "$marker"
            [[ $D_JOB != "${job##*/}" ]] || owned=1
        done
        ((owned)) || drop_job "${job##*/}"
    done
    # A completed job may leave room for another draft but still takes priority
    # over legacy refreshes this pass. A surviving worker blocks both kinds.
    ((in_flight == 0)) || draft_activity=1
    for marker in "$DIR"/drafting/*; do [[ ! -f $marker ]] || return 0; done
    ((STOP == 0)) || return 0
    # Oldest waiting head first, by number among equals. An attempt puts a head
    # behind drafts already waiting, even if the base changes.
    local best='' best_first=0
    for number in $(printf '%s\n' "${!DRAFTS[@]}" | sort -n); do
        IFS=$'\x1f' read -r sha branch base status _ first <<<"${DRAFTS[$number]}"
        [[ $status == go ]] || continue
        # A head that was refreshed is not refreshed again: the new head is judged on its own.
        draft_spent "$number" "$sha" && continue
        read -r tries last <<<"$(draft_tries "$number" "$sha" "$base")"
        ((tries == 0 || $(now) - last >= RETRY_AFTER)) || continue
        last_start=$(state_last "dstart:$number:$sha")
        ((last_start <= first)) || first=$last_start
        if [[ -z $best ]] || ((first < best_first || (first == best_first && number < best))); then best=$number best_first=$first; fi
    done
    if [[ -n $best ]]; then
        draft_activity=1
        draft_start "$best"
    fi
    return 0
}

# drafts_drain — on the way out: wait for the preparation that is running, whose result
# stays for the next loop (nothing is published on the way out).
drafts_drain() {
    local marker
    for marker in "$DIR"/drafting/*; do
        [[ -f $marker ]] || continue
        draft_marker "$marker"
        while draft_child_alive "$D_CHILD"; do sleep 1; done
        if [[ -n $D_JOB && ! -f $DIR/jobs/$D_JOB/result ]] &&
            grep -Eq $'^pr-shepherd: preparation exceeded [0-9]+ seconds\r?$' "$LOGS/draft-$D_PR.log" 2>/dev/null; then
            state_put "dresume:$D_PR:$D_SHA:$D_BASE"
            drop_job "$D_JOB"
            rm -f "$marker"
        fi
    done
}

# ---- one pass ---------------------------------------------------------------------

# queue_drop_judge <PR> <approved at> <removed at> — whether only time limits ended
# the queue run that removed it: every merge_group run of the newest queue commit
# made for it between the two, and every job of its CI run that did not succeed
# (build-test only repeats the others). DROP_WHY says what was found. 0 when they
# did, 1 when not or when anything could not be read, 4 when GitHub refused a
# call. Two calls, and two for each such job; only for a drop.
queue_drop_judge() {
    local pr=$1 after=$2 before=$3 runs jobs created commit id status conclusion path
    local group='' run='' name failed_step suspects='' total=0
    # A log that stops before the runner or the leg ended the job may have lost a
    # failure (read by time_limits).
    local LOG_END='##\[error\](The operation was canceled|guards-[[:alnum:]-]+ exceeded the build and test deadline)'
    DROP_WHY='the queue runs could not be read'
    if ! runs=$(gh api -X GET "repos/$REPO/actions/runs?event=merge_group&per_page=100" --jq ".workflow_runs[] | select(.head_branch | startswith(\"gh-readonly-queue/main/pr-$pr-\")) | [(.created_at | fromdateiso8601), .head_sha, .id, .status, .conclusion // \"-\", .path] | @tsv" </dev/null 2>"$ERR"); then
        refused queue-runs core 1 "$ERR" - && return 4
        return 1
    fi
    runs=$(tr -d '\r' <<<"$runs" | sort -t $'\t' -k1,1nr)
    while IFS=$'\t' read -r created commit id status conclusion path; do
        if ! [[ $created =~ ^[0-9]+$ ]] || ((created < after || created > before)); then continue; fi
        group=${group:-$commit}
        [[ $commit == "$group" ]] || continue
        if [[ $path == .github/workflows/ci.yml* ]]; then
            [[ $status == completed ]] || { DROP_WHY="its CI run $id has not finished"; return 1; }
            [[ $conclusion != success ]] || { DROP_WHY="its CI run $id passed: something else removed it"; return 1; }
            run=$id
        elif [[ $status == completed && $conclusion != success && $conclusion != skipped && $conclusion != neutral ]]; then
            DROP_WHY="the queue run $id of ${path##*/} ended $conclusion"
            return 1
        fi
    done <<<"$runs"
    [[ -n $run ]] || { DROP_WHY='no CI run of its queue entry was found'; return 1; }
    DROP_WHY="the jobs of run $run could not be read"
    if ! jobs=$(gh api -X GET "repos/$REPO/actions/runs/$run/jobs?per_page=100" --jq '.jobs[] | select(.conclusion != "success" and .conclusion != "skipped") | [.id, .name, .conclusion // "-", (any(.steps[]?; .conclusion == "failure"))] | @tsv' </dev/null 2>"$ERR"); then
        refused queue-jobs core 1 "$ERR" - && return 4
        return 1
    fi
    while IFS=$'\t' read -r id name conclusion failed_step; do
        failed_step=${failed_step%$'\r'}
        [[ -n $id && $name != build-test ]] || continue
        # A guards leg fails a step of its own when it reaches its deadline.
        if [[ $conclusion == failure && $name == 'bot-server-gate (guards-'* ]]; then
            :
        elif [[ $conclusion != cancelled || $failed_step != false ]]; then
            DROP_WHY="a step failed in $name (run $run)"
            return 1
        fi
        suspects+="${suspects:+;}$id=$name"
        total=$((total + 1))
    done <<<"$jobs"
    ((total)) || { DROP_WHY="no job of run $run ended at a time limit"; return 1; }
    time_limits "$suspects" || return $?
    DROP_WHY="run $run$LIMIT_NOTE"
    ((!LIMIT_UNREAD)) || { DROP_WHY+='; not everything could be read in full'; return 1; }
    ((LIMITED == total)) || { DROP_WHY+="; $LIMITED of $total failed or cancelled jobs ended at a time limit alone"; return 1; }
}

# requeue_dropped <PR> <head sha> <hold|free> "<removed at> <approved at>" <what is
# said otherwise> — an approved head the queue removed: enqueued once more when
# only time limits ended its queue run, else reported, once for the removal.
requeue_dropped() {
    local pr=$1 sha=$2 held=$3 removed=${4% *} approved=${4#* } said=$5 verdict=0
    local key="approval-note:removed-${4% *}:$1:$2"
    queue_drop_judge "$pr" "$approved" "$removed" || verdict=$?
    ((verdict != 4)) || return 4
    if ((verdict)); then
        NOTE="not enqueued again: $DROP_WHY"
        state_put "$key"
        [[ $MODE != loop ]] || emit_once "$key" NOT-ENQUEUED "$pr" "$said; $NOTE"
        return 0
    fi
    STATE_WORD=ENQUEUED
    detail="approved head ${sha:0:7} left the queue"   # of the pass: the line it prints
    enqueue_pr "$pr" "$sha" "$held" "$key"
}

# write_carried <PR> <new head> <approved head> <main> — the one comment that says an
# approval was carried. It starts with no review marker and no approval record.
write_carried() {
    local body="<!-- pr-shepherd:carried:$2 -->
**Approval carried** from \`$3\` to \`$2\`. The only commit after the approved head is the merge workflow's table merge of main \`$4\`: the watcher merged the two again and got the same tree. This is no new review; the watcher enqueues this head once, as approved."
    gh api -X POST -i "repos/$REPO/issues/$1/comments" -f "body=$body" </dev/null >"$RESP" 2>"$ERR"
}

# enqueue_pr <PR> <head sha> <hold|free> [<key of the removal>] [carried:<approved>:<main>:<written>] — an approved, green, mergeable head (#220):
# the queue's own call (`gh pr merge --squash --auto`), pinned to that head so that a
# push since the poll is refused, and then the hold the reviewer left is removed.
# Nothing else is written. Sets STATE_WORD and NOTE; 4 on a rate limit.
enqueue_pr() {
    local pr=$1 sha=$2 held=$3 removal=${4-} head=${2:0:7} text failures why code=0 once=enqueued:$1:$2
    local carried=${5-} approved main written said="approved head $head"
    if [[ $carried == carried:* ]]; then
        IFS=: read -r _ approved main written <<<"$carried"
        said="approved head ${approved:0:7} carried to $head (table merge of main ${main:0:7})"
    fi
    text="$said is green: enqueued"
    if [[ -n $removal ]]; then
        # The one try after a queue run that only time limits ended: its own event.
        once=requeued:$pr:$sha
        text="approved head $head left the queue on a time limit alone ($DROP_WHY): enqueued again, once"
    fi
    if [[ $DRY_RUN == 1 ]]; then
        NOTE="would run gh pr merge $pr -R $REPO --squash --auto --match-head-commit $sha"
        [[ $held != hold ]] || NOTE+=" and remove the label $HOLD_LABEL"
        [[ -z $removal ]] || NOTE+=" again: $DROP_WHY"
        [[ $MODE != loop ]] || emit_once "$once" ENQUEUED "$pr" "$said is green: would enqueue${removal:+ again: $DROP_WHY}"
        return 0
    fi
    # A carried approval is written on the pull request first: no record, no enqueue.
    if [[ -n ${approved-} && $written == 0 ]]; then
        if ! write_carried "$pr" "$sha" "$approved" "$main"; then
            refused carried core 1 "$ERR" "$RESP" && return 4
            state_put "try:approve:$pr:$sha"
            failures=$(grep -c "^try:approve:$pr:$sha " "$STATE" 2>/dev/null || true)
            STATE_WORD=WAITING
            NOTE="the comment on the carried approval could not be written: nothing enqueued"
            if ((failures >= MAX_TRIES)); then
                STATE_WORD=NOT-ENQUEUED
                detail="$NOTE ($failures times for $head)"
                NOTE=''
                [[ $MODE != loop ]] || emit_once "approve-failed:$pr:$sha" NOT-ENQUEUED "$pr" "$detail"
            fi
            $SLEEP 1
            return 0
        fi
        state_put "carried:$pr:$sha"
        $SLEEP 1
    fi
    if ! gh pr merge "$pr" -R "$REPO" --squash --auto --match-head-commit "$sha" </dev/null >/dev/null 2>"$ERR"; then
        refused enqueue graphql 1 "$ERR" - && return 4
        state_put "try:approve:$pr:$sha"
        failures=$(grep -c "^try:approve:$pr:$sha " "$STATE" 2>/dev/null || true)
        STATE_WORD=WAITING
        why=$(head -c 200 "$ERR" | tr '\r\n' '  ')
        why=${why%"${why##*[! ]}"}
        NOTE="gh pr merge failed: $why"
        if [[ -n $removal ]]; then
            state_put "requeued:$pr:$sha"
            state_put "$removal"
            STATE_WORD=NOT-ENQUEUED
            [[ $MODE != loop ]] || emit_once "$removal" NOT-ENQUEUED "$pr" "enqueuing $head again after a time limit failed: $why"
        elif ((failures >= MAX_TRIES)); then
            STATE_WORD=NOT-ENQUEUED
            detail="gh pr merge failed $failures times for $head: $why"
            NOTE=''
            [[ $MODE != loop ]] || emit_once "approve-failed:$pr:$sha" NOT-ENQUEUED "$pr" "$detail"
        fi
        $SLEEP 1
        return 0
    fi
    state_put "enqueued:$pr:$sha"
    if [[ -n $removal ]]; then
        # The removal is answered: a poll that still shows it says nothing of it.
        state_put "requeued:$pr:$sha"
        state_put "$removal"
    fi
    NOTE=enqueued
    [[ -z $removal ]] || NOTE="enqueued again: $DROP_WHY"
    if [[ $held == hold ]]; then
        # Enqueued, and the hold is owed: a refusal now leaves it to the next pass, which
        # takes it off without a second merge call (the enqueue is recorded above).
        owe hold "$pr" - "$sha" "$HOLD_LABEL after the enqueue" 0
        $SLEEP 1
        if gh api -X DELETE -i "repos/$REPO/issues/$pr/labels/$HOLD_LABEL" </dev/null >"$RESP" 2>"$ERR"; then
            owed_done "$pr" hold
            NOTE+="; $HOLD_LABEL removed"
            text+=", $HOLD_LABEL removed"
        elif refused hold core 1 "$ERR" "$RESP"; then
            text+=", $HOLD_LABEL removal refused (rate limited): will recheck after the pause"
            code=4
        elif grep -qiE 'not found|does not exist|HTTP 404' "$ERR"; then
            owed_done "$pr" hold
            NOTE+="; $HOLD_LABEL was already gone"
        else
            owed_done "$pr" hold
            NOTE+="; could not remove $HOLD_LABEL"
            text+=", $HOLD_LABEL could not be removed"
        fi
    fi
    [[ $MODE != loop ]] || emit_once "$once" ENQUEUED "$pr" "$text"
    $SLEEP 1
    return "$code"
}

# lookup <PR>... — one query for the --wake-on-merge pull requests that are not in
# the open list. Prints "<number> <MERGED|CLOSED|OPEN|NOTFOUND>" lines; returns
# like pass. A number GitHub does not know comes as null with a NOT_FOUND error
# beside the others' data (and gh fails): that alone is not a failed read.
lookup() {
    local owner=${REPO%/*} name=${REPO#*/} number fields='' failed=0
    for number; do fields+=" p$number: pullRequest(number: $number) { state closedAt }"; done
    # shellcheck disable=SC2016  # $owner and $name are GraphQL variables, not shell ones
    local query='query($owner: String!, $name: String!) { repository(owner: $owner, name: $name) {'
    gh api graphql -i -F owner="$owner" -F name="$name" -f query="$query$fields } rateLimit { cost } }" >"$JSON" 2>"$ERR" </dev/null || failed=1
    if refused lookup graphql "$failed" "$ERR" "$JSON"; then return 4; fi
    LOOKUP_COST=$READ_COST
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
    return 1
}

# points <open list> <pages> <lookup> — what a pass costs GitHub, as it reported (--dry-run).
points() {
    if [[ $1 == - || $3 == - ]]; then
        say "points: GitHub did not report the cost of this read"
        return 0
    fi
    local total=$(($1 + $3))
    say "points: open list $1 ($2 pages), lookup $3; $total a pass, about $((total * 3600 / INTERVAL)) an hour at $INTERVAL s"
}

# pass — reads, decides, acts and prints. 0 when it ran; 1 when GitHub could not
# be read (ERR holds why); 4 on a rate limit. Fills WOKEN, MERGED_LIST and
# CLOSED_LIST.
pass() {
    WOKEN=() MERGED_LIST=() CLOSED_LIST=() LOOKUP_COST=0
    local owner=${REPO%/*} name=${REPO#*/} failed=0
    # shellcheck disable=SC2016  # $owner and $name are GraphQL variables, not shell ones
    gh api graphql --paginate --slurp -i -F owner="$owner" -F name="$name" -f query='
        query($owner: String!, $name: String!, $endCursor: String) {
          rateLimit { cost }
          repository(owner: $owner, name: $name) {
            mainRef: ref(qualifiedName: "refs/heads/main") { target { oid } }
            pullRequests(states: OPEN, first: 25, after: $endCursor, orderBy: {field: CREATED_AT, direction: DESC}) {
              pageInfo { hasNextPage endCursor }
              nodes {
                number title body headRefOid isDraft mergeable mergeStateStatus updatedAt
                baseRefName baseRefOid headRefName isCrossRepository isMergeQueueEnabled
                changedFiles
                files(first: 100) { pageInfo { hasNextPage endCursor } nodes { path changeType } }
                labels(first: 30) { pageInfo { hasNextPage } nodes { name } }
                autoMergeRequest { enabledAt }
                mergeQueueEntry { state position }
                comments(last: 100) { pageInfo { hasPreviousPage } nodes { id body createdAt updatedAt authorAssociation lastEditedAt isMinimized author { login } } }
                timelineItems(last: 1, itemTypes: [ADDED_TO_MERGE_QUEUE_EVENT, REMOVED_FROM_MERGE_QUEUE_EVENT]) {
                  nodes { __typename ... on RemovedFromMergeQueueEvent { reason createdAt } }
                }
                removals: timelineItems(last: 2, itemTypes: [REMOVED_FROM_MERGE_QUEUE_EVENT]) {
                  nodes { ... on RemovedFromMergeQueueEvent { createdAt } }
                }
                drafted: timelineItems(last: 1, itemTypes: [CONVERT_TO_DRAFT_EVENT]) {
                  nodes { ... on ConvertToDraftEvent { createdAt } }
                }
                labelled: timelineItems(last: 20, itemTypes: [LABELED_EVENT]) {
                  nodes { ... on LabeledEvent { id createdAt label { name } } }
                }
                since: timelineItems(last: 10, itemTypes: [HEAD_REF_FORCE_PUSHED_EVENT, HEAD_REF_RESTORED_EVENT,
                    REOPENED_EVENT, BASE_REF_CHANGED_EVENT, READY_FOR_REVIEW_EVENT, REMOVED_FROM_MERGE_QUEUE_EVENT]) {
                  nodes {
                    __typename
                    ... on HeadRefForcePushedEvent { createdAt }
                    ... on HeadRefRestoredEvent { createdAt }
                    ... on ReopenedEvent { createdAt }
                    ... on BaseRefChangedEvent { createdAt }
                    ... on ReadyForReviewEvent { createdAt }
                    ... on RemovedFromMergeQueueEvent { createdAt reason }
                  }
                }
                changes: timelineItems(last: 1, itemTypes: [HEAD_REF_FORCE_PUSHED_EVENT, HEAD_REF_RESTORED_EVENT,
                    REOPENED_EVENT, BASE_REF_CHANGED_EVENT, READY_FOR_REVIEW_EVENT, REMOVED_FROM_MERGE_QUEUE_EVENT]) {
                  nodes {
                    ... on HeadRefForcePushedEvent { createdAt }
                    ... on HeadRefRestoredEvent { createdAt }
                    ... on ReopenedEvent { createdAt }
                    ... on BaseRefChangedEvent { createdAt }
                    ... on ReadyForReviewEvent { createdAt }
                    ... on RemovedFromMergeQueueEvent { createdAt }
                  }
                }
                commits(last: 1) { nodes { commit { oid committedDate pushedDate
                  author { user { login } } committer { user { login } }
                  statusCheckRollup { contexts(first: 100) { pageInfo { hasNextPage } nodes {
                    ... on CheckRun {
                      name status conclusion completedAt startedAt databaseId
                      checkSuite { createdAt status conclusion workflowRun { url runNumber event workflow { name resourcePath } } }
                    }
                    ... on StatusContext { context state createdAt }
                  } } } } } }
              }
            }
          }
        }' >"$JSON" 2>"$ERR" </dev/null || failed=1
    # What GitHub refused is read from its response, not searched for in the text of
    # the pull requests (#6162).
    if refused open-list graphql "$failed" "$ERR" "$JSON"; then return 4; fi
    ((!failed)) || return 1
    local open_cost=$READ_COST open_pages=$READ_PAGES
    # Every agent spends the same hourly quota: say it while there is time to stop.
    if [[ $READ_LEFT$READ_RESET =~ ^[0-9]+$ ]] && ((READ_LEFT < QUOTA_LOW)); then
        emit_once "quota:$READ_RESET" QUOTA "$READ_LEFT GraphQL points left until $(date -u -d "@$READ_RESET" +%H:%MZ): the watcher and every agent stop at 0"
    fi
    local plan code=0 looping=0 named=("${NAMED[@]}")
    if [[ $MODE == loop ]]; then
        looping=1
        read_wake_file
        named+=("${FILE_NAMED[@]}")
    fi
    plan=$(SHEPHERD_LOOP=$looping SHEPHERD_NAMED="${named[*]}" classify "$JSON" "${TARGETS[@]}" 2>"$ERR") || code=$?
    if ((code)); then return 1; fi
    [[ ! -s $ERR ]] || cat "$ERR" >&2
    plan=${plan//$'\r'/}
    local -A snapshots=() runner_handled=() runner_seen_run=()

    local us=$'\x1f' tag number STATE_WORD detail action sha why auto kind line event NOTE red_key

    # The named pull requests that are not in the answer, looked up before anything
    # is written: a failed lookup ends the pass, and a label added by it would
    # never reach WAKE.
    local absent=() found=''
    DRAFTS=()
    MAIN_OID=''
    while IFS=$us read -r tag number STATE_WORD detail action sha why auto; do
        # Save tracking before a refusal can interrupt the pass. A PR may
        # merge while its first hold removal is still outstanding.
        if [[ $tag == TRACK ]]; then
            state_put "$number"
            [[ $number != open:* ]] || unset "SENT[over:${number#open:}]"
        elif [[ $tag == MAIN ]]; then
            MAIN_OID=$number
        elif [[ $tag == SNAP ]]; then
            snapshots[$number-hold]=$STATE_WORD
            snapshots[$number-comment]=$detail
        elif [[ $tag == DRAFT ]]; then
            # head, branch, main commit, status (go, wait or no), the builder (or why not), first seen
            DRAFTS[$number]="$STATE_WORD$us$detail$us$action$us$sha$us$why$us$auto"
        elif [[ $tag == HUNG ]]; then
            [[ -z ${SENT[$STATE_WORD]-} ]] || continue
            [[ $MODE != loop ]] || emit HUNG "$number" "$detail" || return 1
            SENT[$STATE_WORD]=1
            state_put "$STATE_WORD"
            WOKEN+=("$number (hung: $detail)")
            echo "$number HUNG $detail"
        elif [[ $tag == LOSSWAIT ]]; then
            runner_handled[$number]=1
            runner_seen_run[$STATE_WORD]=1
        elif [[ $tag == LOSSSPENT ]]; then
            runner_seen_run[$STATE_WORD]=1
        elif [[ $tag == LOSSLATE ]]; then
            runner_needs_agent "runner-silent:$STATE_WORD" "$number" "$(job_said "$detail") lost its machine; the retry has not finished after $action min"
        elif [[ $tag == LOSS ]]; then
            local loss_code=0
            retry_runner_losses "$number" "$STATE_WORD" "$detail" "$action" || loss_code=$?
            case $loss_code in
                0) runner_handled[$number]=1 ;;
                4) return 4 ;;
            esac
        elif [[ $tag == RED ]]; then
            [[ ! ${runner_handled[$number]-} ]] || continue
            # Use the head from the open list, before lookups, enqueues or
            # refreshes can make that snapshot any older.
            red_key="draft-red:$number:$STATE_WORD"
            [[ -z ${SENT[$red_key]-} ]] || continue
            # action: the legs a time limit may have ended; sha: 1 when nothing else is red.
            if [[ -n $action ]]; then
                time_limits "$action" || return $?
                if [[ $sha == 1 && -z $LIMIT_NOTE ]]; then
                    # A cancelled run with no limit is not red; an unread one is tried again.
                    if [[ $LIMIT_UNREAD == 0 ]]; then
                        SENT[$red_key]=1
                        state_put "$red_key"
                    fi
                    continue
                fi
                detail+=$LIMIT_NOTE
            fi
            [[ $MODE != loop ]] || emit RED "$number" "$detail" || return 1
            SENT[$red_key]=1
            state_put "$red_key"
            WOKEN+=("$number ($detail)")
            echo "$number RED $detail"
        fi
        [[ $tag != PR || $auto != named ]] || absent+=("$number")
    done <<<"$plan"
    # Before the lookups and refreshes below, which can take minutes.
    start_commander
    if ((${#absent[@]})); then
        # Not in a command substitution: what the lookup learns of a refusal is wanted here.
        lookup "${absent[@]}" >"$FOUND" || return $?
        found=$(<"$FOUND")
    fi
    if [[ $DRY_RUN == 1 ]]; then
        points "$open_cost" "$open_pages" "$LOOKUP_COST"
    fi
    local -A looked=() closed_at=() current_heads=() partial_labels=() resumed=()
    local closed
    while read -r number line closed; do
        [[ -n $number ]] || continue
        looked[$number]=$line
        closed_at[$number]=${closed%$'\r'}
    done <<<"$found"

    # Both reads worked. Replay only now, before any new actions.
    ((!PAUSED)) || end_pause
    replay_owed "$plan" || return $?
    if [[ $MODE == loop && $DRY_RUN == 0 ]]; then
        while IFS=$us read -r tag number sha; do
            if [[ $tag == LIVE ]]; then current_heads[$number]=$sha
            elif [[ $tag == PARTIAL ]]; then partial_labels[$number]=1
            fi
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

    local legacy=() draft_activity=0
    while IFS= read -r line; do
        IFS=$us read -r tag number STATE_WORD detail action sha why auto <<<"$line"
        if [[ $tag == REC ]]; then
            state_put_at "$number" "${STATE_WORD:-$(now)}"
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
        if [[ ${runner_handled[$number]-} && ( $action == note:red* || $action == refresh:red || $action == label:red ) ]]; then
            continue
        fi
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
            approve:*) enqueue_pr "$number" "$sha" "$kind" '' "$why" || { [[ $? != 4 ]] || return 4; } ;;
            requeue:*) requeue_dropped "$number" "$sha" "$kind" "$auto" "$why" || { [[ $? != 4 ]] || return 4; } ;;
            note:*)
                # A reason an approved head was not enqueued: said once for each head and reason.
                state_put "approval-note:$kind:$number:$sha"
                [[ $MODE != loop ]] || emit_once "approval-note:$kind:$number:$sha" NOT-ENQUEUED "$number" "$detail"
                ;;
            refresh:*) legacy+=("$line"); continue ;;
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
    # Report and enqueue approved heads before attempting a draft publish, which
    # can wait on Git transport. A legacy refresh can build the same projects,
    # so leave it for a pass without any draft refresh work.
    ((STOP == 0)) || return 0
    drafts_step || return $?
    for line in "${legacy[@]}"; do
        ((STOP == 0)) || break
        IFS=$us read -r tag number STATE_WORD detail action sha why auto <<<"$line"
        NOTE="waiting for draft refresh"
        if ((draft_activity == 0)); then
            NOTE=''
            refresh_pr "$number" "${action#*:}" "$sha" "$why" "$auto" || { [[ $? != 4 ]] || return 4; }
        fi
        line="$number $STATE_WORD $detail${NOTE:+; $NOTE}"
        if [[ $MODE == once || ${LAST[$number]-} != "$line" ]]; then echo "$line"; fi
        LAST[$number]=$line
    done
    return 0
}

# ---- a refusal is a pause (#6170) -------------------------------------------------

# refusal_pause — the loop's answer to a refusal: wait for the time GitHub stated
# (else 60 s, doubling to 900 s), say PAUSED once for the pause, and let the caller
# read again. Returns 1 when the refusals go on after the waits: after 3 refusals that
# each followed a full stated wait, or 6 in a row that stated no time.
refusal_pause() {
    local seconds stated=0 until kind="short refusal"
    if [[ -n $REFUSAL_WAIT ]]; then
        seconds=$REFUSAL_WAIT stated=1 UNSTATED=0
    else
        UNSTATED=$((UNSTATED + 1))
        seconds=$((60 << (UNSTATED > 4 ? 4 : UNSTATED - 1)))
        ((seconds <= 900)) || seconds=900
    fi
    # The server delay is a lower bound. A new pass also rereads every PR.
    ((seconds >= INTERVAL)) || seconds=$INTERVAL
    if ((PRIOR_STATED)); then AFTER_STATED=$((AFTER_STATED + 1)); else AFTER_STATED=0; fi
    if ((AFTER_STATED >= 3 || UNSTATED >= 6)); then
        event_hourly rate ERROR "GitHub still refuses ($REFUSAL_RESOURCE) after the waits; stopping the shepherd"
        say "GitHub still refuses after the waits; stopping the shepherd"
        return 1
    fi
    [[ $REFUSAL_KIND != quota ]] || kind="hourly quota used up"
    until=$(($(now) + seconds))
    if ((!PAUSED)); then
        PAUSED=1 PAUSE_SINCE=$(now)
        state_put watch:limit-since
        emit PAUSED "GitHub refused $REFUSAL_RESOURCE ($kind); next read at $(stamp_of "$until")"
    fi
    state_put_at watch:limit-until "$until"
    say "GitHub refused $REFUSAL_RESOURCE ($kind); next read in $seconds s"
    nap "$seconds"
    PRIOR_STATED=0
    ((STOP != 0 || !stated)) || PRIOR_STATED=1
    return 0
}

# end_pause — a read worked after a pause.
end_pause() {
    local minutes=$((($(now) - PAUSE_SINCE) / 60))
    ((minutes >= 0)) || minutes=0
    state_put watch:limit-over
    emit RESUMED "reads work again after $minutes min"
    PAUSED=0
}

# resume_pause — a loop that was killed or stopped during a pause waits out the rest of
# it (never more than an hour) and does not say PAUSED again; its first read that works
# says RESUMED.
resume_pause() {
    local since until left
    # Record order survives a clock correction or two transitions in one second.
    since=$(awk '$1 == "watch:limit-since" && $2 ~ /^[0-9]+$/ { start=$2 }
                 $1 == "watch:limit-over" { start=0 } END { print start+0 }' "$STATE" 2>/dev/null)
    ((since > 0)) || return 0
    until=$(state_last watch:limit-until)
    [[ $MODE != loop ]] || { PAUSED=1 PAUSE_SINCE=$since; }
    left=$((until - $(now)))
    ((left > 0)) || return 0
    ((left <= 3660)) || left=3660
    if [[ $MODE == once ]]; then
        say "GitHub refused an earlier call; the next read is allowed at $(stamp_of "$(($(now) + left))")"
        exit 3
    fi
    say "a pause of an earlier loop has $left s to run"
    nap "$left"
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
    rm -f "$JSON" "$ERR" "$RESP" "$FOUND"
    [[ $LOCKED == 1 ]] || return 0
    if [[ $MODE == loop ]]; then emit STOPPED "(exit $code)"; fi
    # A loop that lost its guard may have a successor, whose pid file this is by now.
    local recorded=''
    [[ ! -f $DIR/pid ]] || read -r recorded <"$DIR/pid"
    [[ $recorded != "$$" ]] || rm -f "$DIR/pid"
    trap '' PIPE
    { printf '.' >&"$GUARD_INPUT"; } 2>/dev/null   # the guard may have ended already
    # The lock is free once the guard is gone; a signal here must not cut that short.
    await "$GUARD_PID"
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
    PYTHON=$(command -v python || command -v python3) || { echo "pr-shepherd: python is not on PATH" >&2; exit 3; }
    if ((stop_only)); then
        stop_loop
        exit 0
    fi

    command -v gh >/dev/null || { echo "pr-shepherd: gh is not on PATH" >&2; exit 3; }
    if ! [[ $DRAFT_TIMEOUT =~ ^[1-9][0-9]{0,5}$ ]]; then
        say "draft preparation timeout must be a positive whole number of seconds"
        exit 2
    fi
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
    mkdir -p "$LOGS" "$DIR/refreshing" "$DIR/drafting" "$DIR/owed" || { echo "pr-shepherd: cannot write $DIR" >&2; exit 3; }
    EVENTS=$DIR/events
    STATE=${SHEPHERD_STATE:-$DIR/state}
    JSON=$(mktemp "$DIR/answer.XXXXXX") || exit 3
    ERR=$(mktemp "$DIR/errors.XXXXXX") || { rm -f "$JSON"; exit 3; }
    RESP=$(mktemp "$DIR/response.XXXXXX") || { rm -f "$JSON" "$ERR"; exit 3; }
    FOUND=$(mktemp "$DIR/lookup.XXXXXX") || { rm -f "$JSON" "$ERR" "$RESP"; exit 3; }
    INTERVAL=$interval
    declare -gA LAST=() SENT=() DRAFTS=()
    trap cleanup EXIT
    trap request_stop INT TERM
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
    PAUSED=0 PAUSE_SINCE=0 AFTER_STATED=0 UNSTATED=0 PRIOR_STATED=0
    if [[ $MODE == loop ]]; then
        read_state=$(awk '$1 == "watch:read-error" || $1 == "watch:read-ok" { last = $1 } END { print last }' "$STATE" 2>/dev/null)
        [[ $read_state != watch:read-error ]] || outage=1
    fi
    resume_pause
    local lost=0
    while ((STOP == 0)); do
        if ! guard_held; then
            lost=1
            emit ERROR "the lock guard of $DIR has ended: stopping; start the watch again"
            break
        fi
        state_prune
        code=0
        check_disk || code=$?
        check_commander
        ((STOP == 0)) || break
        if ((code == 0)); then
            pass
            code=$?
        fi
        if ((code == 0 && STOP == 0)); then
            check_scheduled
            code=$?
        fi
        # Reads may work while every attempt to write is refused.
        if ((code != 4)); then
            AFTER_STATED=0 UNSTATED=0 PRIOR_STATED=0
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
            # GitHub refused a call. A loop waits for the reset and goes on; --once says
            # when the next read is allowed and exits.
            if [[ $MODE == loop ]]; then
                refusal_pause && continue
            else
                say "GitHub refused $REFUSAL_RESOURCE; the next read is allowed at $(stamp_of "$(($(now) + ${REFUSAL_WAIT:-60}))")"
            fi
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
    # A preparation that is running finishes first (its result stays for the next loop).
    [[ $DRY_RUN == 1 ]] || drafts_drain
    ((!lost)) || exit 3
    exit 130
}

# Sourced (to try one function), it only defines.
[[ ${BASH_SOURCE[0]} != "$0" ]] || main "$@"
