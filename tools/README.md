# tools/

Scripts for working on the repository. All run under Git Bash (Windows) or bash.

| Script | What it is for | Tests |
| --- | --- | --- |
| `test-slot.sh`, `test-slot.ps1` | Runs tests with at most 3 test runs at once on the machine, each for a limited time (30 minutes; `-Timeout`). | `test-slot.tests.ps1` |
| `pr-refresh.sh` | Brings one pull request up to date: merges `main`, regenerates drifted tables, re-runs known flaky failures, re-enqueues. | `pr-refresh.tests.sh` |
| `pr-shepherd.sh` | Watches the open pull requests and wakes a session only when one needs an agent. | `pr-shepherd.tests.sh` |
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
`<!-- pr-shepherd:<kind>:<sha> -->` in the comment, and a state file under `$TMPDIR`).
`pr-refresh.sh` is tried at most three times for one commit, five minutes apart.
After a rejected push, the shepherd checks the current state in its next scheduled pass.
A pull request that refresh had taken out of the merge queue is labelled on that pass if it
conflicts with `main`, else when it is still not queued 20 minutes after the last push.
Remove the label `needs-agent` when the agent has finished, not when it takes the pull
request over: the agent is timed only while the label is on (below). A new head commit is
judged again.

**A quiet agent** (#5851). An agent can stop without a word, so every open pull request
with the label `needs-agent` or `hold` is timed, except a draft and one the merge queue can still
merge. The time runs from the first pass that saw the label on the head commit, or from the
last comment written or edited since. After 45 minutes (`--quiet-after MINUTES`) the pass
prints `<number> NEEDS-AGENT <label>, no activity for <m> min` and wakes, once for each
head commit. It costs no extra GitHub call. Only
commits and comments count, so an agent that is running tests looks quiet: when woken for
this, check the agent on the pull request and replace it only if it has stopped.

**Which pull requests are watched.** An open, non-draft pull request that has auto-merge
on, is in the merge queue, or has the label `shepherd` (the way a pull request with
auto-merge off opts in); also one the queue dropped in the last 6 hours. Pull request
numbers on the command line limit the pass to them. The holder handles refreshes and
triage on a pull request labelled `hold`, even when it is named on the command line.
The shepherd reports `HELD <number> conflicts with main; the holder refreshes` once per head
commit and continues tracking merges or closures requested with `--wake-on-merge`.

### Starting it: the wake contract

A session starts the watcher once, in the background, and does nothing else about pull
requests until it is woken:

```bash
tools/pr-shepherd.sh --loop          # run in the background; it ends only to wake you
```

- `--loop` keeps running (`--interval N`, N of 90 or more). It exits **0** with a last line
  `WAKE <numbers>` only when a pass newly added the label `needs-agent` to at least one
  pull request, or found one whose agent went quiet (that number is followed by
  `(<label>, no activity for <m> min)`). Start an agent for each number in that line
  (one board item per agent); for a quiet one, check the old agent has stopped first.
- It exits **3** on an error it cannot get past (reading the pull requests fails three
  times in a row, or the rate limit does not clear) and **2** on a bad command line.
- `--once` makes one pass and prints `WAKE <numbers>` or `QUIET`, exit 0.
- `--dry-run` decides and prints what it would do, writes nothing to GitHub and runs no
  refresh (`would label needs-agent and comment: ...`).
- `--repo OWNER/NAME` changes the repository that is read (default `Majik-Gaming/majik`);
  refreshes always act on the repository `pr-refresh.sh` is checked out in.

Agents never poll GitHub themselves: they do not run this script in a loop and do not
call the API to wait for a check. Everything else a session needs to know about a pull
request comes from this script's lines or its wake.

It never merges, closes or force-pushes, and never enqueues a pull request that was not
already set to auto-merge; only `pr-refresh.sh` pushes, enqueues or dequeues, by its own rules.
Labels and comments go through the REST API, a second apart.

Tests: `tools/pr-shepherd.tests.sh` (canned answers; no network). CI runs it in the
`engine` shard.
