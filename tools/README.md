# tools/

Scripts for working on the repository. All run under Git Bash (Windows) or bash.

| Script | What it is for | Tests |
| --- | --- | --- |
| `test-slot.sh`, `test-slot.ps1` | Runs tests with at most 3 test runs at once on the machine, each for a limited time (30 minutes; `-Timeout`). | `test-slot.tests.ps1` |
| `pr-refresh.sh` | Brings one pull request up to date: merges `main`, regenerates drifted tables, re-runs known flaky failures, re-enqueues. | `pr-refresh.tests.sh` |
| `pr-shepherd.sh` | Watches the open pull requests; one long-running loop that writes an event line when a session is wanted. | `pr-shepherd.tests.sh` |
| `catalog.sh` | Generates the seven catalog reports into `artifacts/catalog/`, or into `--out DIR`, and prints the summary and the first 20 units of `next.tsv`. This is the command a planner runs; it reads only the checkout. Use `--update-facts` to refresh the tracked facts after regenerating records. | `CatalogFactGuardTests`, `CatalogCalculationTests`, `AbilityCatalogGuardTests` |
| `status-page/build-status.mjs` | Builds the public ability status page from the catalog tables (Node). | `status-page/build-status.test.mjs` |
| `status-page/catalog-current.mjs` | Labels a publication with its source SHA and compares the hosted reports with a fresh build. | `status-page/catalog-current.test.mjs` |

## The ability status page

The [ability status page](https://majik-gaming.github.io/majik/) and the seven public reports come from a single build of
`main`. Read `catalog/revision.json` beside the page for the full source SHA, report names and checksums.
`status-page.yml` deploys on every push to `main` and builds only on branch dispatches.

```bash
tools/catalog.sh
node tools/status-page/build-status.mjs _site/index.html artifacts/catalog
node --test tools/status-page/*.test.mjs
```

The generator stops, naming the file, when a column it reads is missing or a row has a status it does not know. A new
status of the catalog writer (`Majik.Core.Api.Tests/Catalog/AbilityCatalog.cs`) is added to its `stages` map.

`catalog-current.yml` checks the published revision and every report daily. It independently builds the pinned main
revision and compares the bytes before any repair. If it fails, dispatch `status-page` on current `main` and rerun
`catalog-current` when deployment succeeds. `catalog-history.yml` records the daily totals on the `metrics` branch.

## pr-shepherd.sh

One script in place of a watcher for each pull request (#5369). Every pass makes **one**
GraphQL call for all open pull requests, and in a loop never more often than every 90
seconds (the secondary rate limit is shared by every agent on the account). It prints one
line per pull request, `<number> <STATE> <detail>`, and acts on these cases:

| State | Meaning | What it does |
| --- | --- | --- |
| `MERGING` | In the merge queue (read from the queue entry; GitHub clears the auto-merge flag when it queues) | nothing |
| `WAITING` | GitHub is computing mergeability, checks are running, the push was less than 90 s ago, or the pull request recently left the queue | nothing |
| `OK` | All green, nothing wanted | nothing |
| `RED` | A required check failed (a CI job or `dco`). A pull request with a failed check keeps auto-merge on and never queues | runs `pr-refresh.sh --rerun-flaky` (known flaky failures, table drift); what it cannot fix gets the label `needs-agent` and one comment naming the failed checks |
| `CONFLICT` | Conflicts with `main`, so GitHub starts no CI run | runs `pr-refresh.sh`; `NEEDS-AGENT` from it gets the label |
| `DROPPED` | The merge queue removed it (failed check, conflict, timeout) in the last 6 hours | runs `pr-refresh.sh`, which re-enqueues; `NEEDS-AGENT` from it gets the label |
| `NO-CI` | 10 minutes after the head commit (or the last update of the pull request) CI or `dco` never started, or the CI jobs finished and `build-test` never reported | label `needs-agent` and a comment "CI never started for <sha>" |
| `STUCK` | Green with auto-merge on, and no queue entry 20 minutes after the push | runs `pr-refresh.sh` (up to date, auto-merge set again); not queued after 3 tries: label and comment |
| `IDLE` | Green, label `shepherd`, auto-merge off 30 minutes after the push | label `needs-agent` and one comment; it never sets auto-merge itself |
| `UNMERGEABLE` | Its merge queue entry is `UNMERGEABLE`, seen for 3 minutes | runs `pr-refresh.sh`, which trial-merges `main`: generated tables only in conflict are rebuilt (out of the queue, pushed, auto-merge set again); any other conflict gets the label, naming the files; so does an entry that merges cleanly with `main`. One behind other entries with no conflict with `main` waits for them, an hour at most. One that left the queue during the refresh and was not queued again gets the label |
| `REFRESHED` | `pr-refresh.sh` pushed, re-ran or re-enqueued it | nothing more |
| `ENQUEUED` | A reviewer's recorded approval names the current head, every check on it is green and GitHub reports it `MERGEABLE` ([approved heads](#approved-heads)) | `gh pr merge <N> --squash --auto --match-head-commit <head>`, then removes the label `hold` if it is on; one event per head |
| `NOT-ENQUEUED` | An approval exists but the head cannot be enqueued: a draft, a push since the approval, red checks, a conflict with `main`, `needs-agent`, a queue removal after the approval, or three failed merge calls | nothing; one event per head and reason |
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
| `WAKE <number> <reason>` | Labelled `needs-agent` now: start an agent. With `..., no activity for <m> min`: check its agent has stopped before replacing it. `draft conflicts with main after required checks passed`: tell its builder to refresh. `draft is green but client-contract is red`: read that log |
| `ENQUEUED <number> approved head <sha> is green: enqueued[, hold removed]` | The approved head went green and the shepherd enqueued it. Nothing to do; `MERGED` follows |
| `NOT-ENQUEUED <number> <reason>` | An approved pull request was not enqueued, and why (a push since the approval: a reviewer approves the new head; red checks: its builder; a conflict: refresh it and approve the new head). Once per head and reason |
| `READY <number> <why>; route <who>; built by <provider>` | Start the reviewer the route names, on the other provider. When `<why>` is `draft is green`, `gh pr ready <number>` first |
| `MERGED <number>`, `CLOSED <number>` | A tracked pull request is over; said once, also across restarts |
| `HELD <number> conflicts with main; ...` | A held pull request needs its holder to refresh it; once per head commit |
| `GONE <number> not found: ...` | A number in the list is not a pull request: correct the list |
| `DISK <free> GiB free ...` | Still below 10 GiB after the prune: free space |
| `ERROR <what>` | GitHub cannot be read or the list has an invalid entry. The loop stops on a rate limit |
| `OK <what>` | It reads again |
| `STOPPED (exit <n>)` | The loop ended. Exit 3 indicates a rate limit or startup error. Read the preceding error before restarting |

**Drafts** (`Majik-Gaming/majik.project#203`) are their builder's: never refreshed, labelled or commented on.
Every open draft is read. A draft with successful `build-test` and `dco`, all other checks successful, neutral or
skipped, and GitHub reporting `MERGEABLE` with no conflict gets `READY` once per head. The `needs-agent` label
or a review-start comment (beginning `<!-- review:start -->`) suppresses the event.
If the required checks passed on the current head but the draft conflicts with `main`, the first pass that sees
the conflict wakes the session so the builder can refresh. The wake is recorded once per head across restarts.
The shepherd waits for a scheduled pass to confirm mergeability before reporting `READY`.
Other red or conflicted drafts without `needs-agent` wake once per head after `--quiet-after` minutes without a
new commit or comment, unless the failing client contract has its own wake. The shepherd never marks a draft ready.

**Reviewers** (`Majik-Gaming/majik.project#204`).

- **The shepherd holds nothing.** It writes no label of its own and no comment. `hold` stays a person's or
  an agent's act: the main session labels a pull request `hold` when it marks it ready and starts a
  reviewer, and the reviewer approves the head it reviewed ([approved heads](#approved-heads)); the
  shepherd removes `hold` only in the one case where it enqueues that approved head. While `hold` is on a pull request
  out of draft, the shepherd leaves its refreshes and triage to the holder, reports its conflicts
  (`HELD`), times it (`hold, no activity for <m> min`), and tracks it to its merge or closure.
- **`READY`** is said for a green draft (above) and for a green pull request out of draft with no
  reviewer, once for each head commit. Both require GitHub to report `MERGEABLE` with no conflict. Out of
  draft the shepherd looks for a pull request with no `hold`, no `needs-agent`, no `shepherd`
  label, no review start comment (`<!-- review:start -->`, which the reviewer posts first), no auto-merge
  request, no queue entry or queue event, and 90 s since the later of the commit time and the
  last pull request update (giving auto-merge time to settle). On a draft only a review start or `needs-agent`
  hides it, not `hold`. A pull request
  whose older comments the poll cannot all read (it reads the last 100) and that has no recorded review
  start is not called `READY`: it wakes the session once for each head (`WAKE <n> green; check older comments
  for a review start before assigning a reviewer`). The review handoff stays in effect while the pull
  request meets these conditions. Ordinary `UNQUEUED` triage still applies after a review has started.
- **Once for each head after a lost state directory.** "Once" is kept in the state file (`ready:<n>:<sha>`).
  If that file is lost, a head GitHub still shows as taken is not said again: a review start comment, or
  (out of draft) a `hold`. Otherwise one `READY` repeats for that head: a draft, and a pull request out of draft
  that nobody has held or started a review on. The repeat is one event, never a write to GitHub. A review
  that was already running when the new watcher first started, with neither `hold` nor a review start
  comment, is such a case: at rollout label each one `hold`, or note it in the state file as
  `reviewed:<number> <epoch>`; a running review on a draft needs the review start recorded, as `hold` does
  not hide a draft.
- **Route.** `route architect (<what>: <file>)` when a changed file matches a row of
  [`review-routes.txt`](review-routes.txt) (the umbrella `CLAUDE.md` list of crucial or complex changes, as path
  regexes), else `route reviewer`. Missing routes, incomplete file lists and renames whose source path
  GitHub does not return go to the architect. A row that matches no tracked file fails the tests.
- **Provider.** The body's `Built by: Claude` or `Built by: Codex` line supplies the provider. The event names
  the other provider for review. With no recognized attribution, it reports `built by unknown`.
- The open-list poll reads readiness, the first 100 changed files and the pull request body together.
  The shepherd uses that response to emit `READY`. On a rate limit it exits without retrying.

### Approved heads

`Majik-Gaming/majik.project#220`. A reviewer who cannot wait for CI (every Codex reviewer, and any reviewer
who pushed a fix) records its approval and ends; the shepherd enqueues the head when it goes green.

- **The record.** A pull request comment whose body *starts with* `<!-- review:approved <40-hex head sha> -->`,
  posted after the reviewer's last push, by someone with write access (`authorAssociation` OWNER, MEMBER or
  COLLABORATOR; the repository is public, so anyone else's comment counts for nothing). The verdict
  comment can carry it. `gh pr comment <N> -R Majik-Gaming/majik --body-file <file>` writes it for a Claude and
  a Codex reviewer alike. Only the full sha counts; a quotation, a prefix, a short sha or a marker later in the
  comment is not a record. The poll reads it from the last 100 comments it already reads (it adds each
  comment's `createdAt` and `authorAssociation` to the one query: no extra call).
- **A push cancels it.** The sha is compared with the head of the same answer. Any later commit (a
  builder's, a push by somebody else, a `pr-refresh.sh` merge of `main`) makes the comment name another
  head, so it approves nothing and the pull request goes back to a reviewer. Deleting or editing the comment
  withdraws it; so does labelling the pull request `needs-agent`. The merge call carries
  `--match-head-commit <sha>`, so a push between the poll and the call is refused by GitHub too.
- **Enqueued** (`ENQUEUED`) when, in one answer: it is not a draft; an approval names exactly the head and is
  newer than any merge queue removal; every check on that head succeeded, was neutral or skipped (`build-test`
  and `dco` included, and `client-contract`); GitHub reports `MERGEABLE` with no conflict; and it has no
  auto-merge, no queue entry and no `needs-agent`. It runs `gh pr merge <N> --squash --auto
  --match-head-commit <sha>`, the queue's own call; then removes `hold` if the pull request has it, and never
  otherwise. A failed call is tried again after 5 minutes, three times at most, then said once. A recorded
  `enqueued:<N>:<sha>` keeps it to one enqueue for each head, across restarts.
- **Not enqueued** (`NOT-ENQUEUED <N> <reason>`, once for each head and reason, `hold` left as it is): a draft;
  the approval names another head; checks failed on the approved head (they are named); conflicts with `main`;
  labelled `needs-agent`; the approval is older than the queue's removal of the pull request; or the merge call
  failed three times. Checks still running and mergeability still being computed are waits, not decisions: no
  event, the next pass looks again.
- **A person's limits.** Every agent shares one GitHub account, so the record is only as trustworthy as the
  agents that write it: builders never post one (`builder.md`). `--dry-run` decides and prints and writes
  nothing.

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
are also watched and refreshed like any other. Pull requests labelled `hold` need no entry, so every pull
request that was held is reported when it merges or closes. A new watch skips merges and closures from before the watch began.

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
It puts one label on, `needs-agent`, and writes one comment with it. Labels and comments go through the REST API, a second apart.

Tests: `tools/pr-shepherd.tests.sh` (canned answers; no network). CI runs it in the
`factories` shard of `core-tests` (the script checks need no test run of their own, #6111).
