# tools/

Scripts for working on the repository. All run under Git Bash (Windows) or bash.

| Script | What it is for | Tests |
| --- | --- | --- |
| `test-slot.sh`, `test-slot.ps1` | Runs tests with at most 3 test runs at once on the machine, each for a limited time (30 minutes; `-Timeout`). | `test-slot.tests.ps1` |
| `pr-refresh.sh` | Brings one pull request up to date: merges `main`, regenerates drifted tables, re-runs known flaky failures, re-enqueues. | `pr-refresh.tests.sh` |
| `pr-shepherd.sh` | Watches the open pull requests; one long-running loop that writes an event line when a session is wanted. | `pr-shepherd.tests.sh` |
| `catalog.sh` | Regenerates the ability catalog. | (guard test) |
| `status-page/build-status.mjs` | Builds the public ability status page from the catalog tables (Node). | `status-page/build-status.test.mjs` |

## The ability status page

<https://majik-gaming.github.io/majik/> shows the figures of `Majik.Core/CardData/Catalog` (#5812).
`.github/workflows/status-page.yml` rebuilds and deploys it on every push to `main`; it is not a required check.

```bash
node tools/status-page/build-status.mjs _site/index.html   # build it locally, then open the file
node --test tools/status-page/build-status.test.mjs        # its tests
```

The generator stops, naming the file, when a column it reads is missing or a row has a status it does not know. A new
status of the catalog writer (`Majik.Core.Api.Tests/Catalog/AbilityCatalog.cs`) is added to its `stages` map.

## pr-shepherd.sh

One script in place of a watcher for each pull request (#5369). Every pass makes **one**
GraphQL call for all open pull requests, and in a loop never more often than every 90
seconds (the secondary rate limit is shared by every agent on the account). It prints one
line per pull request, `<number> <STATE> <detail>`, and acts on these cases:

| State | Meaning | What it does |
| --- | --- | --- |
| `MERGING` | In the merge queue (read from the queue entry; GitHub clears the auto-merge flag when it queues) | nothing |
| `WAITING` | Checks running, or within 90 s of a push, or left the queue less than a minute ago (the entry clears shortly before the state flips to merged) | nothing |
| `OK` | All green, nothing wanted | nothing |
| `RED` | A required check failed (a CI job or `dco`). A pull request with a failed check keeps auto-merge on and never queues | runs `pr-refresh.sh --rerun-flaky` (known flaky failures, table drift); what it cannot fix gets the label `needs-agent` and one comment naming the failed checks |
| `CONFLICT` | Conflicts with `main`, so GitHub starts no CI run | runs `pr-refresh.sh`; `NEEDS-AGENT` from it gets the label |
| `DROPPED` | The merge queue removed it (failed check, conflict, timeout) in the last 6 hours | runs `pr-refresh.sh`, which re-enqueues; `NEEDS-AGENT` from it gets the label |
| `NO-CI` | 10 minutes after the head commit (or the last update of the pull request) CI or `dco` never started, or the CI jobs finished and `build-test` never reported | label `needs-agent` and a comment "CI never started for <sha>" |
| `STUCK` | Green with auto-merge on, and no queue entry 20 minutes after the push | runs `pr-refresh.sh` (up to date, auto-merge set again); not queued after 3 tries: label and comment |
| `IDLE` | Green, label `shepherd`, auto-merge off 30 minutes after the push | label `needs-agent` and one comment; it never sets auto-merge itself |
| `UNMERGEABLE` | Its merge queue entry is `UNMERGEABLE`, seen for 3 minutes | runs `pr-refresh.sh`, which trial-merges `main`: generated tables only in conflict are rebuilt (out of the queue, pushed, auto-merge set again); any other conflict gets the label, naming the files; so does an entry that merges cleanly with `main`. One behind other entries with no conflict with `main` waits for them, an hour at most. One that left the queue during the refresh and was not queued again gets the label |
| `REFRESHED` | `pr-refresh.sh` pushed, re-ran or re-enqueued it | nothing more |
| `NEEDS-AGENT` | Carries the label (just now or earlier) | nothing: an agent has it. After `--quiet-after` minutes (45) with no new commit and no new or edited comment, it wakes the session again (below) |

A comment and label are added once for each head commit (a hidden marker
`<!-- pr-shepherd:<kind>:<sha> -->` in the comment, and the state file in its directory).
`pr-refresh.sh` is tried at most three times for one commit, five minutes apart.
After a rejected push, the shepherd checks the current state in its next scheduled pass.
A pull request that refresh had taken out of the merge queue is labelled on that pass if it
conflicts with `main`, else when it is still not queued 20 minutes after the last push.
Remove the label `needs-agent` when the agent has finished, not when it takes the pull
request over: the agent is timed only while the label is on (below). A new head commit is
judged again.

**A quiet agent** (#5851). An agent can stop without a word, so every open pull request
with the label `needs-agent` or `hold` is timed, except a draft and one the merge queue can still
merge (a red or conflicted draft without `needs-agent` is timed too, below). The time runs from the first pass that saw the label on the head commit, or from the
last comment written or edited since. After 45 minutes (`--quiet-after MINUTES`) the pass
prints `<number> NEEDS-AGENT <label>, no activity for <m> min` and wakes, once for each
head commit. It costs no extra GitHub call. Only
commits and comments count, so an agent that is running tests looks quiet: when woken for
this, check the agent on the pull request and replace it only if it has stopped.

**Which pull requests are watched.** An open, non-draft pull request that has auto-merge
on, is in the merge queue, or has the label `shepherd` (the way a pull request with
auto-merge off opts in); also one the queue dropped in the last 6 hours. Pull request
numbers on the command line limit the pass to them. The holder handles refreshes and
triage on a pull request labelled `hold`, even when it is named on the command line (on a draft the
label changes nothing).
The shepherd reports `HELD <number> conflicts with main; the holder refreshes` once per head
commit. A loop tracks every pull request it has seen with `hold` and reports when it is merged or
closed, also after the label is gone; this alone never refreshes or labels it.

### One loop, and the events it writes

A session starts the watcher once, in the background, and follows its events file (#5975):

```bash
shepherd_dir="${TMPDIR:-/tmp}/pr-shepherd-Majik-Gaming-majik"
mkdir -p "$shepherd_dir"
touch "$shepherd_dir/events"
# Start the follower and watcher as separate background tasks, in this order:
tail -n 0 -F "$shepherd_dir/events"
tools/pr-shepherd.sh --loop
```

Each wake is appended as a line to `events`. The file rotates at 1 MiB and the previous file is retained as `events.1`. Keep the follower on `events`.

| Event line (after the UTC time) | Meaning, and what the session does |
| --- | --- |
| `WAKE <number> <reason>` | Labelled `needs-agent` now: start an agent. With `..., no activity for <m> min`: check its agent has stopped before replacing it. `draft is green but client-contract is red`: read that log |
| `READY <number> <why>; route <who>; built by <provider>` | Start the reviewer the route names, on the other provider. When `<why>` is `draft is green`, `gh pr ready <number>` first |
| `MERGED <number>`, `CLOSED <number>` | A tracked pull request is over; said once, also across restarts |
| `HELD <number> conflicts with main; ...` | A held pull request needs its holder to refresh it; once per head commit |
| `GONE <number> not found: ...` | A number in the list is not a pull request: correct the list |
| `DISK <free> GiB free ...` | Still below 10 GiB after the prune: free space |
| `ERROR <what>` | GitHub cannot be read or the list has an invalid entry. The loop stops on a rate limit |
| `OK <what>` | It reads again |
| `STOPPED (exit <n>)` | The loop ended. Exit 3 indicates a rate limit or startup error. Read the preceding error before restarting |

**Drafts** (`Majik-Gaming/majik.project#203`) are their builder's: never refreshed, and commented on only by the one comment that records their `hold-auto` (below).
Every open draft is read. One whose checks all concluded as success, neutral or skipped, with `build-test`
and `dco` successful and no conflict, is reported `READY` once for each head commit, unless it has the label
`needs-agent` or a reviewer has started. `hold` does not hide it. A red or conflicted draft with no new commit or comment for `--quiet-after` minutes
wakes once per head (`red draft, no activity`) unless its failing client contract has its own wake. The shepherd never marks a draft ready.

**Reviewers** (`Majik-Gaming/majik.project#204`).

- **`hold-auto` at first sight.** The first pass that sees a pull request puts the shepherd's own label
  `hold-auto` on it, once: a draft, or one that nobody has queued or asked to merge (no auto-merge, no queue
  event, no label `hold`, `shepherd` or `needs-agent`, no review started). Out of draft it waits for the 90 s
  grace period first. `hold` stays a person's or agent's label: the shepherd never adds or removes it, and
  both pause refreshes and triage. Nobody else uses `hold-auto`.
- **Ownership is on GitHub.** Before the label the shepherd writes one comment that begins with
  `<!-- pr-shepherd:hold-auto -->`. It records the first-sight decision and proves the label is the
  shepherd's, so a state directory that is lost or new changes nothing: a `hold-auto` somebody removed is not
  put back (the comment is there), and a pull request whose comments the poll cannot all see and that shows no
  marker is left unlabelled. Removing a label is by name, so the shepherd removes only `hold-auto`: a
  reviewer's `hold`, even one replaced between two polls, is never touched. If the label write fails
  after the comment, the pull request stays unheld (an `ERROR` event says so in a loop).
- **Automatic release.** When a pull request out of draft is asked to merge (auto-merge or the queue), the
  shepherd removes `hold-auto`, but only when the comment or its state record shows it put the label there.
  A `hold-auto` it cannot show is its own is left on and reported once as `ERROR hold-auto on #<n> is not
  provably the shepherd's own`.
- **`READY`** is said for a green draft (above) and for a green pull request out of draft with no reviewer,
  once per head. For an open pull request out of draft, the shepherd also checks that it has never queued
  and has no auto-merge request. An existing manual `hold` stays with its holder, including at rollout.
  The reviewer posts a comment beginning with `<!-- review:start -->`.
  If the poll cannot see all the comments and has no record of a review start, it wakes the session to
  check the older comments.
  *One-time rollout effect.* A review that was already running when the new watcher first started, with
  neither the label `hold` nor a `<!-- review:start -->` comment, cannot be told from a pull request that
  waits for one: nothing on GitHub or in the state file records it, and the shepherd does not guess. Such a
  pull request gets one `READY` for its head. Before the first start, label each of them `hold` (the reviewer
  rule already says so) or note it in the state file as `reviewed:<number> <epoch>`.
- **Route.** `route architect (<what>: <file>)` when a changed file matches a row of
  [`review-routes.txt`](review-routes.txt) (the umbrella `CLAUDE.md` list of crucial or complex changes, as path
  regexes), else `route reviewer`. Missing routes, incomplete file lists and renames whose source path
  GitHub does not return go to the architect. A row that matches no tracked file fails the tests.
- **Provider.** `built by claude|codex, review with <the other>`, from the body line `Built by:`, the
  commits' `Co-Authored-By` trailers, or the legacy Claude Code footer, in that order. With no match it
  reports `built by unknown`.
- The open-list poll reads readiness, the first 100 changed files and the latest 50 commit messages together.
  It does not make another read to emit `READY`. On a rate limit the shepherd exits without retrying.

**Disk space.** Each pass first checks the free space of the umbrella's volume. Below 30 GiB it runs
`tools/prune-worktrees.mjs --apply` from the umbrella root (`SHEPHERD_UMBRELLA` when the engine checkout
is not inside it), at most once an hour, never two at once, and a stop waits for it. Still below 10 GiB it
reports `DISK`, at most once an hour while space stays low. `--dry-run` never prunes.

**The list.** Put pull request numbers to be told about in `wake-on-merge` in the same directory,
separated by spaces, commas or lines (`# ` starts a comment):

```bash
echo 5975 >>"${TMPDIR:-/tmp}/pr-shepherd-Majik-Gaming-majik/wake-on-merge"
```

It is read every pass, so add and remove numbers without a restart. These numbers (and `--wake-on-merge`)
are also watched and refreshed like any other. Pull requests labelled `hold` or `hold-auto` need no entry, so every pull
request the shepherd held is reported when it merges or closes. A new watch skips merges and closures from before the watch began.

**Its directory** is `$TMPDIR/pr-shepherd-<owner>-<repo>`, or `--dir DIR` (`SHEPHERD_DIR`): `events`,
`wake-on-merge`, `state`, `lock`, `pid`, `refreshing/`, `pruning` and `logs/`. The first start in the default directory
copies the state file of the older script (`$TMPDIR/pr-shepherd-state-<repo>`).

**Restarting.** A repository and state directory each allow one writer at a time. A second `--loop` or `--once` exits 4. Use the same `TMPDIR` for starts of the same watch. After the script changes,
run `tools/pr-shepherd.sh --restart` (in the background, like `--loop`); to end it, `--stop`. Both,
and SIGTERM or SIGINT, let a running prune and a running `pr-refresh.sh` finish, and act on its answer, first. A loop that
was killed outright (a harness that stops the background task) leaves a marker in `refreshing/`: the
next one waits for that refresh, checks the current pull request head before applying a completed answer, and retries an interrupted attempt.

- `--interval N` (N of 90 or more) sets the time between passes. Open pull requests are read by page. A separate batch reads tracked numbers outside the open list.
- `--once` makes one pass and prints `WAKE <numbers>` or `QUIET` (and `DONE merged=... closed=...`
  for `--wake-on-merge` numbers), exit 0; 3 when GitHub cannot be read.
- `--dry-run` decides and prints what it would do, writes nothing to GitHub, runs no refresh and
  writes no events.
- `--repo OWNER/NAME` changes the repository that is read (default `Majik-Gaming/majik`);
  refreshes always act on the repository `pr-refresh.sh` is checked out in.

Agents never poll GitHub themselves: they do not run this script in a loop and do not
call the API to wait for a check. Everything else a session needs to know about a pull
request comes from this script's lines and events.

It never merges, closes or force-pushes, and never enqueues a pull request that was not
already set to auto-merge; only `pr-refresh.sh` pushes, enqueues or dequeues, by its own rules.
It puts two labels on: `hold-auto` (above) and `needs-agent`. Labels and comments go through the REST API, a second apart.

Tests: `tools/pr-shepherd.tests.sh` (canned answers; no network). CI runs it in the
`engine` shard.
