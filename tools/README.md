# tools/

Scripts for working on the repository. All run under Git Bash (Windows) or bash.

| Script | What it is for | Tests |
| --- | --- | --- |
| `test-slot.sh`, `test-slot.ps1` | Runs tests with at most three normal slots. Direct solution tests require `-m:1`. A `dotnet test` of all of Core or Api tests needs [`--full "<reason>"`](../docs/reference/testing.md#whole-runs-of-the-large-suites). The default time limit is 30 minutes and `-Timeout` changes it. Runs that start no `testhost` take `--light`, a class of their own; a mutation loop takes a slot [for each mutant](../docs/reference/testing.md#mutation-loops). `test-slot-times.ps1` summarizes the [wait and run times](../docs/reference/testing.md#wait-and-run-times) the wrapper records. | `test-slot.tests.ps1` |
| `pr-refresh.sh` | Brings one pull request up to date: merges `main`, regenerates drifted tables, re-runs known flaky failures, re-enqueues. | `pr-refresh.tests.sh` |
| `pr-shepherd.sh` | Watches the open pull requests; one long-running loop that writes an event line when a session is wanted. | `pr-shepherd.tests.sh` |
| `check-checkout-timeouts.py` | Every workflow that checks a repository out sets `GIT_HTTP_LOW_SPEED_LIMIT` and `GIT_HTTP_LOW_SPEED_TIME`, so a fetch that receives nothing for a minute ends and the checkout tries again. A workflow that the merge queue runs (`merge_group`) gives each checkout one minute, then retries it in a second step; a checkout that only runs after a failure is left out, and so are pull-request-only workflows, where a slow one holds up one pull request and cannot remove it from the queue. A fetch or push that a workflow runs itself repeats three times in its own step. | the `plan` job of `ci.yml` runs it |
| `rules-map.sh` | Builds the rules map in `artifacts/rules-map/` and prints status totals. Use `--changes` to print changed rules and `--inventory FILE` for citation totals and unlisted numbers. | `RulesMapGuardTests`, `RulesMapTests` |
| `catalog.sh` | Generates the catalog reports into `artifacts/catalog/` or `--out DIR`. It prints the summary and the first 20 entries from `parts.tsv` and `next.tsv`. Use `--update-facts` to refresh the tracked family facts and `pins.tsv`. `--releasable --check` is the [daily releasable check](../docs/reference/card-data.md#releasable-check). | `CatalogFactGuardTests`, `CatalogCalculationTests`, `AbilityCatalogGuardTests`, `CatalogPartPlanTests`, `releasable-check.tests.sh` |
| `covering-tests.sh` | Prints the `dotnet test` lines for the tests that cover your diff against `origin/main` (or a base you name), ready for `test-slot.sh`. Runs nothing; the routing is the rows of `covering-tests.tsv` and `covering-tests/`. | `scripts/covering-tests.py --self-test` |
| `card-guards.sh` | Runs the per-card guards over only the cards your diff changes, against `origin/main` (or a base you name). | `scripts/covering-tests.py --self-test`, `CardFilterTests` |
| `full-check.sh` | Before a push: builds the projects you changed against `origin/main` with analyzers on, which a local build skips, and runs the guard that asks for or refuses `[OwnCardRows]`. | `tools/full-check.tests.sh` |
| `status-page/build-status.mjs` | Builds the public ability status page from the catalog tables (Node). | `status-page/build-status.test.mjs` |
| `status-page/history.mjs`, `estimate.mjs`, `progress.mjs`, `progress-charts.js` | The page's progress graphs and rough estimate ([below](#the-ability-status-page)). | `status-page/history.test.mjs`, `status-page/estimate.test.mjs`, `status-page/progress.test.mjs` |
| `status-page/refresh-commander.mjs` | Measures the status page's Commander figures from the private deck fixtures after each merge and publishes a change to the `status-data` branch ([how it runs](../docs/reference/proofs.md#the-status-pages-commander-figures)). | `status-page/refresh-commander.test.mjs`, `status-page/commander-push.test.mjs` (real git, a local remote) |
| `status-page/fetch-retry.mjs` | Tries a `git fetch` again when its ref lock was refused or the ref moved (another fetch of the same clone); nothing else. `pr-refresh.sh` (`fetch_retry`) holds the same rule in shell, and also tries a transfer that stood still again. | `status-page/fetch-retry.test.mjs` (real git), `pr-refresh.tests.sh` |
| `status-page/commander-data.mjs` | The strict check of the published figures, and the choice between the branch and the checked-in copy. | `status-page/commander-data.test.mjs`, `status-page/commander-publication.test.mjs` |
| `status-page/catalog-current.mjs` | Labels a publication with its source SHA and compares the hosted reports with a fresh build. | `status-page/catalog-current.test.mjs` |

## covering-tests.sh

Which tests to run before a push, chosen from the diff and not from memory (#6171). CI is the full run; a green selection
never certifies a head.

```bash
tools/test-slot.sh -- dotnet build <test project>   # once each; the printed lines use --no-build
tools/covering-tests.sh         # the diff against the merge base of origin/main and HEAD
tools/covering-tests.sh <base>  # or against another base (a branch, tag or commit)
```

It reads the diff of the working tree (committed, staged, unstaged, deleted, moved and new files) and
the rows of `tools/covering-tests.tsv` and `tools/covering-tests/*.tsv`, and prints one pasteable line per test project, then a closing line. A clean tree prints
nothing; a bad base or table prints on standard error and exits non-zero. It builds, fetches and runs nothing, and no
path or table cell is put on a command line unchecked: the lines hold only identifiers matched against a strict pattern.
Paste each line, one at a time (a test run takes a slot; at most 3 run on the machine at once).

**A new row goes in a new file**, `tools/covering-tests/<your branch>.tsv` (lower case, `/` as `-`). Two branches
then never add at one point, so a merge to `main` leaves the other pull requests free of conflicts.
`covering-tests.tsv` keeps the earlier rows and takes no new ones (removing or changing a stale row is fine: a
changed row counts as a new one). If your branch added rows to it, `tools/covering-tests.sh --move-rows` moves
them to your file; `tools/pr-refresh.sh` does the same when it merges `main` into a branch, and the self-test
fails the pull request's CI until it is done. A file in the folder that is not a well-formed `.tsv` of rows (or
`README.md`) is an error. A row that two files hold counts once, and the self-test notes it.

**A row file** has one selector per line: `path project kind target seconds evidence` (the header of the file says what
each is). A path of `@always` is a source, syntax, assembly or inventory scan with no game in it and under 10 s; the
set totals under 120 s, and a typical family or mechanism diff selects under 240 s (excluding the build and the wait for
a slot). The self-test fails when the always rows exceed that, using the seconds recorded in the table. A class that is
slower, or that plays a game, is selected by path rows instead: the directory of the code it guards. A changed test file
selects the classes it declares (`touched` rows).

**A new guard, scan or inventory class** needs a row (the self-test lists the ones that have none): an `@always` row if
it is a cheap scan with no game in it, else a path row naming the code it guards. Record its seconds from a run:
`tools/test-slot.sh -- dotnet test <project> --no-build --filter "FullyQualifiedName~<ns>.<Class>." --logger trx`, the
test times of the class summed.

The row key is the first four columns.
If a changed test project has files without a matching row, the printer reports it on stderr.
Run the affected tests and add the corresponding rows before pushing.

**A miss** (a head red in CI on a test the selection did not name): record it as a fixture
(`scripts/covering-tests-fixtures/README.md`), add the narrowest reusable row to your branch's file with the pull request as evidence, and run
`python3 scripts/covering-tests.py --self-test`. A test no path reaches is recorded in the fixture as out of reach.

## card-guards.sh

A change that makes cards playable is mostly red in tests that no changed path selects. This runs the per-card
guards and the family tests over the changed cards only, and the tests that name those cards, before the push. `covering-tests.sh` prints it whenever a card file changed.

```bash
tools/test-slot.sh -- dotnet build <test project>   # after the last change; the runs use --no-build
tools/card-guards.sh          # the cards changed since the merge base of origin/main and HEAD
tools/card-guards.sh <base>   # or against another base
```

- **Cards:** the names on the added, removed and changed rows of `Majik.Core/CardData/Records/*.tsv`, the `CardName`
  of changed files under `CardData/Defined/` and `CardData/Factories/`, and the `name` of changed
  `CardData/Cards/*.json`. A face names its whole card; a factory or JSON card that is not in the pool is left out, and a
  factory that states no card name is reported, each with a note.
- **Classes:** three sources, never a namespace.
  - Every family class that declares a `[Trait("ReleaseCohortFiltered", "check")]` method runs those methods, and
    every family class with a `[ProvesFamily]` sweep and no such method runs whole. Both are read from the sources,
    so a new family needs no row.
  - Every test class of `Majik.Core.Tests` and `Majik.Core.Api.Tests` whose source names a changed card (`"Name"`, or
    one face of it) or a changed factory or definition class. A guard is left out, since it judges the whole pool,
    except a family game test that carries the trait for its CI leg (a `Families` class not named `*GuardTests`).
  - The `@cards` rows: one test class each (`scripts/covering-tests.py` rejects a namespace). Give a class one when it
    declares no such check and has caught, or plays, changed cards that its source does not name.
- **How:** the script writes the cards to a temporary file, names it in `MAJIK_GUARD_CARDS`, and runs the classes of
  one test project at a time (through `test-slot.sh` on Windows; directly on other systems, where there is no slot wrapper).
  In WSL it refuses: the test limit is the machine's and the wrapper does not run there, so use Git Bash.
  The filter goes in a run settings file (`TestCaseFilter`), so it has no length limit: on a command line, Git Bash
  started by a Windows program cuts an argument with a space, `(` or `*` at 8,186 characters.
- **It checks the filter and budget.** Before running any test, it lists each assembly's tests with and without
  the run settings. It prints the case count and largest classes and refuses a filter that selects different
  tests than intended or more than 2,000 discovered cases per project. Use `--max-cases N` to override.
  Discovery counts distinct method names. The TRX checks the actual results and reports when theory rows
  push a run over budget or a class takes more than triple or less than a third of its recorded time.
  `CardFilter` supplies the changed cards to the per-card helpers and theories.
- **It refuses an out-of-date build**, since `--no-build` would pass on the old assemblies. `Directory.Build.targets`
  writes `<project>.build-inputs` beside each assembly after every successful build. A listed file that is newer than
  that list or gone, a new C# or globbed data file that is not listed, and a project with no list or assembly, in the
  test projects or in any project they reference, each stop the run before a test starts. A file that was only
  rewritten is current again after a build. A new worktree, or one built before this check, needs one build.
- **It fails** when no card file changed or names a card, when a name is not in the pool, when a `@cards` class is gone
  or a filter is rejected or matches no test, when the list did not reach the test host, and when either project fails.
- **CI never sets the variable** and runs every card; the filter and the script refuse to run there, and the filter
  refuses a `MAJIK_UPDATE_*` or `MAJIK_REGEN_*` switch, so no table is written from a part of the cards. It also refuses a
  list the script did not mark (`<list>.card-guards`), so a variable set by hand narrows no run.

A green card run does not certify a head: it does not see a change that breaks a card it does not touch. When the diff
changes other files under `Majik.*`, the run prints `NOT COVERED` with their number and the covering selection as
`tools/test-remote.sh` lines, to run on GitHub's runners after a commit and push.

**A new per-card guard** takes its cards from one of the points above and adds its `@cards` row.

## The ability status page

The page’s release headings come from the first `# ` line of new card release files. Write one short
sentence describing what a player can do with those cards. Run
`node tools/status-page/check-release-headings.mjs` to check newly added files against
`MAJIK_RATCHET_BASE` or `HEAD^1`.

The [ability status page](https://majik-gaming.github.io/majik/) and the seven public reports come from a single build of
`main`. Read `catalog/revision.json` beside the page for the full source SHA, report names and checksums.
`status-page.yml` deploys on every push to `main`, and on the dispatch that follows a publication of the
[Commander figures](../docs/reference/proofs.md#the-status-pages-commander-figures); it builds only on branch dispatches.

With `STATUS_CARD_BIN` the build asks GitHub when each change merged, so `gh` must be signed in.

```bash
MajikStampCommit=true tools/catalog.sh --out artifacts/catalog
STATUS_CARD_BIN=Majik.Core.Api.Tests/bin/Debug/net10.0 \
  COMMANDER_DATA_REF=origin/status-data HISTORY_DATA_REF=origin/metrics \
  node tools/status-page/build-status.mjs artifacts/index.html artifacts/catalog
tools/test-slot.sh --light -- node --test tools/status-page/*.test.mjs
```

The generator checks counts, reconciles row and family totals and rejects unknown row statuses. A new
status of the catalog writer (`Majik.Core.Api.Tests/Catalog/AbilityCatalog.cs`) is added to its `stages` map.

**Progress graphs.** Built from two branches, read as data that could hold anything (`history.mjs` checks every value):
`metrics` (`catalog-history.tsv`, `HISTORY_DATA_REF`) for the card pool and the history of `status-data`
(`COMMANDER_DATA_REF`) for the decks. A source that cannot be read leaves its graphs out with a warning; a local build
without the two variables has no graphs. A reading's time is that of the commit that first wrote it. Catalog readings
later than the built commit are dropped, so a page rebuilt later is byte for byte the same. A history line without the
one-card-only count is older counting and is not drawn. The estimate (`estimate.mjs`) is a range between two
assumptions, the last 7 days' pace, and the last 14 days' pace falling to a third for the cards not yet playable with a
reading of one card only (summary metric `cards not yet playable with a reading of one card only`); it says
"No estimate" with under three days of readings, no gain, or an end more than ten years away.

`catalog-current.yml` checks the published revision, page HTML and every report daily. It independently builds the pinned main
revision and compares the bytes before any repair. If it fails, dispatch `status-page` on current `main` and rerun
`catalog-current` when deployment succeeds. `catalog-history.yml` records the daily totals on the `metrics` branch.

For the cards whose only missing reading is a given part, supply its node ID from `parts.tsv`.
This selection has a definition, clears the listed holds and has no separate wiring requirement.

```sh
awk -F '\t' -v id=NODE_ID 'NR > 1 && $2 == "no" && $4 == "no" && $7 == id && $9 == "" { print $1 }' artifacts/catalog/needs.tsv
```

## pr-refresh.sh: prepare, publish and merge-only (#6178)

`--merge-only` gives the holder of a pull request a way to merge `main` in without acting on the queue, when there is a
reason to. The other calls
are used by the watcher to refresh a conflicted draft while it keeps polling (below).

| Call | What it does |
| --- | --- |
| `--merge-only [--even-if-clean] <PR>...` | The holder's merge, for a pull request held for review. A branch with no conflict is left alone (`SKIPPED (no conflict: the queue tests the merge)`): GitHub does not report `CONFLICTING` and a text trial merge with `main` is clean. A mergeability GitHub has not computed is settled by the trial merge; a trial merge that fails is not clean and pushes nothing. `--even-if-clean` merges all the same, for a check that is red for something `main` fixed or a change that must use something that just landed. Reads the pull request once; merges `main` in and pushes only when it is open, from this repository, based on `main`, not a protected branch, with no merge queue entry and auto-merge off. It never dequeues, sets auto-merge, re-runs or enqueues, and it is not refused by a red run. The push is refused unless the branch is still at the head that was read. `--dry-run` and `--no-regenerate` apply. Prints `REFRESHED`, `REGENERATED`, `NEEDS-AGENT` (source conflict, a failed generator or guard, a regression) or `SKIPPED` (with why) |
| `--prepare <job> <PR> <branch> <head> <main>` | Merges the pinned `main` (a full SHA that is a commit of `main`) into the pinned `head` of `branch` (full SHA) in a throwaway worktree, regenerates as above and signs the merge commit, then stops: no push, no `gh`. The candidate is kept by the private ref `refs/pr-refresh-jobs/<job>` and a versioned result is written atomically to `<jobs dir>/<job>/result`. A branch that is not at `head` is `stale`. Prints `PREPARED <PR> (<kind>; <candidate>)`, `NEEDS-AGENT`, or `SKIPPED`. No CI result is asked for: a red or missing run on the head does not veto a merge that only brings `main` in |
| `--publish <job> <PR> <branch> <head> [<current main>]` | Pushes the candidate of a prepared job once with an ordinary push. A pre-push guard checks that the remote still advertises `head` for exactly that branch, including when it was deleted or rewound. Publish validates the result, its age (`RESULT_MAX_AGE`, one hour by default) and the candidate's two parents. With `<current main>` (a full SHA, as the caller read it) that is not the main the job was prepared against, it fetches `main` and refuses (`SKIPPED (main moved: ...)`) unless that commit is a commit of `main`, descends from the job's main and still merges with the candidate in text; an unchanged main costs no fetch. The caller revalidates its own snapshot before publishing and reconciles a failed or interrupted push from the next complete snapshot. Prints `REFRESHED <PR> (published <sha>)`, `REGENERATED <PR> (published <sha>)` or `SKIPPED` |
| `--discard <job>` | After preparation has stopped, removes the job's refs, result and any abandoned worktree. Prints `DISCARDED <job>` or `SKIPPED` on cleanup failure |

`--jobs-dir <dir>` (else `PR_REFRESH_JOBS`, else `pr-refresh-jobs` under the temporary folder) holds one folder per job. A job name
starts with a letter or digit and can also contain dots, dashes and underscores. It must be a valid Git ref component and unique
within the repository while the job exists. The result has one `key<TAB>value` per line (`version` (1), `job`, `pr`, `branch`,
`head`, `main`, `time`, `outcome` (`prepared`, `current`, `conflict`, `failed`, `stale`, then `published`), `kind` (`refreshed` or
`regenerated`), `reason` (for a conflict: `source`, `rows`, `regeneration`, `legacy-owner`, `registry`, `retired` or `unresolved`),
`candidate`, `files` and `what`, both on one line with control characters replaced by `?`). A file with a key missing, repeated or unknown
is not a result. Nothing in it is ever evaluated. The three job calls take neither `--dry-run` nor `--regenerate` (usage error, exit 2). A
run that is stopped (`SIGTERM`, `SIGINT`) after its current build leaves no job folder, ref or worktree and pushes nothing.
After a hard kill, `--discard` can locate the worktree and fetch ref by job name. A failed publish leaves the candidate
available for the caller and makes no follow-up remote call. These modes sign merge commits with the automation identity
`Majik pr-refresh`. `--merge-only` stops its batch on a failed GitHub read or transport failure.

## pr-shepherd.sh

One script in place of a watcher for each pull request (#5369). Every pass makes **one**
GraphQL call per page of open pull requests, and in a loop never more often than every 90
seconds (the secondary rate limit is shared by every agent on the account). It prints one
line per pull request, `<number> <STATE> <detail>`, and acts on these cases:

| State | Meaning | What it does |
| --- | --- | --- |
| `MERGING` | In the merge queue (read from the queue entry; GitHub clears the auto-merge flag when it queues) | nothing |
| `WAITING` | GitHub is computing mergeability, checks are running, the push was less than 90 s ago, or the pull request recently left the queue | nothing |
| `OK` | All green, nothing wanted | nothing |
| `RED` | A required check failed (a CI job or `dco`). A watched pull request with a failed check keeps auto-merge on and never queues. See also the [read-only RED event](#red-drafts) | runs `pr-refresh.sh --rerun-flaky` (known flaky failures, table drift); what it cannot fix gets the label `needs-agent` and one comment naming the failed checks |
| `CONFLICT` | Conflicts with `main`, so GitHub starts no CI run | runs `pr-refresh.sh`; `NEEDS-AGENT` from it gets the label |
| `DROPPED` | The merge queue removed it (failed check, conflict, timeout) in the last 6 hours | runs `pr-refresh.sh` for ordinary drops. [Recorded approvals](#approved-heads) have separate recovery rules, with [one enqueue after a slow-runner drop](#approved-heads) |
| `NO-CI` | 10 minutes after the head commit (or the last update of the pull request) CI or `dco` never started, or the CI jobs finished and `build-test` never reported | label `needs-agent` and a comment "CI never started for <sha>" |
| `STUCK` | Green with auto-merge on, and no queue entry 20 minutes after the push | runs `pr-refresh.sh` (up to date, auto-merge set again); not queued after 3 tries: label and comment |
| `IDLE` | Green, label `shepherd`, auto-merge off 30 minutes after the push | label `needs-agent` and one comment unless an approved head is being handled |
| `UNMERGEABLE` | Its merge queue entry is `UNMERGEABLE`, seen for 3 minutes | runs `pr-refresh.sh`, which trial-merges `main`: generated tables only in conflict are rebuilt (out of the queue, pushed, auto-merge set again); any other conflict gets the label, naming the files; so does an entry that merges cleanly with `main`. One behind other entries with no conflict with `main` waits for them, an hour at most. One that left the queue during the refresh and was not queued again gets the label |
| `REFRESHED` | `pr-refresh.sh` pushed, re-ran or re-enqueued it | nothing more |
| `HUNG` | A check on the head is [past its job limit](#hung-checks) | The watcher only reports it |
| `ENQUEUED` | A reviewer's recorded approval names the current head, every check on it is green and GitHub reports it `MERGEABLE` ([approved heads](#approved-heads)) | `gh pr merge <N> --squash --auto --match-head-commit <head>`, then removes the label `hold` if it is on; one event per head |
| `NOT-ENQUEUED` | The record, target or history is insufficient, or the head is blocked by a draft, push, failure, conflict, `needs-agent`, a `hold` newer than the approval, queue removal or exhausted retries | nothing; one event per head and reason, and per queue removal |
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
head commit. A held head with an [approval](#approved-heads) is instead timed for 12 hours from the
latest of its approval, `hold` and push, then wakes once. It costs no extra GitHub call. Only
commits and comments count, so an agent that is running tests looks quiet: when woken for
this, check the agent on the pull request and replace it only if it has stopped.

**Which pull requests are watched.** An open, non-draft pull request that has auto-merge
on, is in the merge queue, or has the label `shepherd` (the way a pull request with
auto-merge off opts in); also one the queue dropped in the last 6 hours. Pull request
numbers on the command line limit the pass to them. The holder handles refreshes and
triage on a pull request labelled `hold`, even when it is named on the command line (a held draft is
not refreshed either).
The shepherd reports `HELD <number> conflicts with main; the holder refreshes (head <sha7>, notify its reviewer now)` once per head
commit. It reports `WAKE ... held head changed` when the head moves, unless a review is live or the approval already
names the new head. A review is live here from a trusted, unedited `review:start` (the held quiet timer's rules) until
any later comment (a verdict or a decline), for at most the review quiet time (120 minutes).
A loop tracks every pull request it has seen with `hold` and reports when it is merged or
closed, also after the label is gone; this alone never refreshes or labels it.

**Drafts that conflict with main (#6178).** A draft whose head has stood 180 seconds (first seen by the watcher, for each
head) and conflicts with `main` is refreshed by the watcher with `pr-refresh.sh --prepare`, then `--publish` on the next pass:
one preparation is started for each pass, the draft waiting longest first, and the loop keeps polling while it runs.
A retry goes behind drafts already waiting. Legacy refreshes wait while a draft refresh is active. The watcher never
refreshes a draft that is from a fork, not based on `main`, has auto-merge set or a queue entry, has a live review (a trusted
`review:start` newer than the newest conversion to draft), has the label `hold` or `needs-agent`, or whose labels or older
comments were not all read; the builder is told once (a held draft is reported `HELD` instead, a `needs-agent` one is its
agent's). The main it merges is the tip of `main`, read by the open-list query (never the pull
request's `baseRefOid`, which stays at its last update). Before it publishes, the head, that tip and those conditions are
read again from the newest poll; `--publish` checks a candidate whose `main` has moved since. Prepare and publish verify that Git's effective destination matches the watched repository. A preparation
that is out of date is discarded. A real source conflict wakes the builder (once per head), naming the files (whole names,
about 1000 characters of them, then `and <n> more`); a head that was woken for or refreshed is neither prepared again nor
called `pending` when `main` moves,
a refresh the watcher cannot do (a regeneration that gets worse) wakes it too, a failed one is tried three times, five minutes
apart. A stopped loop waits for its preparation, which has a 45-minute wall-clock limit including builds and slot waits.
It cleans up a timed-out preparation. The next loop revalidates any completed result before publishing.
Until the first refresh it publishes, its `REFRESH` event says that it is the first (to be watched and recorded on #6178).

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
| `WAKE <number> <reason>` | Labelled `needs-agent` now: start an agent. With `..., no activity for <m> min`: check its agent has stopped before replacing it. `hold, approved head <sha7> still waiting to land after <m> min`: see who lands it. `NEEDS-AGENT: <job> lost its machine again`, `...; GitHub did not confirm the retry` or `...; the retry has not finished after <m> min`: see that job. `draft conflicts with main in <files>: its builder resolves (head <sha7>, built by <provider>)`: a real conflict or a refresh the watcher cannot do; tell the builder, once for each head. `draft conflicts with main and the watcher does not refresh it (<why>)`: a draft the watcher leaves alone (fork, auto-merge, queue entry, live review, ...); its builder refreshes it. `held head changed <old> -> <new>, notify reviewer and review again`: a push to a held pull request, tell its reviewer. `draft is green but client-contract is red`: read that log. `its text still says that the builder is at work, last commit <n> min ago`: see whether that builder [still runs](#builder-at-work) |
| `RERUN <number> <job> lost its machine` | Information only. The job got the shutdown message, or failed with no failed step, and the failed jobs of its ended run were started again, once per head and job. A retry not finished after an hour is woken for. A run whose jobs or logs cannot be read is tried three times |
| `RED <number> <failed jobs> (<sha7>); built by <provider>` | A [required check failed](#red-drafts). Tell the builder or, for a held pull request out of draft, its reviewer. Start a fix agent if needed. Once per head |
| `HUNG <number> <check> running <n> min (<sha7>)` | Verify the [overdue check](#hung-checks) is still running, then [cancel and rerun](../docs/reference/ci-and-merging.md) a hung small job |
| `REFRESH <number> <what>` | Information only, nothing to do: a conflicted draft is `pending` (once per head and main, until that head is woken for or refreshed), `draft refreshed <old> -> <new>, waiting for CI`, `draft refresh refused: <why>` or `draft refresh discarded: <why>`. The first refresh the watcher publishes says so, and is to be watched and recorded on Majik-Gaming/majik#6178 |
| `ENQUEUED <number> approved head <sha> is green: enqueued[, hold removed]` | The queue command succeeded. Check the line for a failed label removal. Tracked PRs get a separate merge or closure event |
| `ENQUEUED <number> approved head <sha> left the queue on a time limit alone (...)` | The one [enqueue after a slow-runner drop](#approved-heads). Nothing to do |
| `NOT-ENQUEUED <number> <reason>` | Check the reason. Send changed heads or incomplete records to a reviewer, failed checks to the builder and conflicts to the holder. Investigate drops and exhausted retries. Once per head and reason |
| `READY <number> <why>; route <who>; built by <provider>` | Start the reviewer the route names, on the other provider. When `<why>` is `draft is green`, `gh pr ready <number>` first |
| `MERGED <number>`, `CLOSED <number>` | A tracked pull request is over; said once, also across restarts |
| `HELD <number> conflicts with main; ...` | A held pull request needs its holder to refresh it; once per head commit |
| `GONE <number> not found: ...` | A number in the list is not a pull request: correct the list |
| `DISK <free> GiB free ...` | Still below 10 GiB after the prune: free space |
| `COMMANDER-REFRESH <what>` | A [refresh](../docs/reference/proofs.md#the-status-pages-commander-figures) of the status page's Commander figures failed or could not start, has had no success for over a day, seen by the loop for 2 hours (read its `refresh.log`), or needs the recorded games. `cleared: ...` when it succeeds again |
| `PAUSED GitHub refused <resource> (<hourly quota used up\|short refusal>); next read at <UTC time>` | GitHub refused a call (a rate limit). The loop waits for the time GitHub stated and reads again; nothing to do. Once for each pause |
| `RESUMED reads work again after <m> min` | The first read that worked after a `PAUSED`; once for each pause |
| `QUOTA <n> GraphQL points left until <UTC time> ...` | Under 1,000 of the account's hourly points are left: find what is spending them. Once for each quota window |
| `SCHEDULED-RED <workflow> <run url>[ (...)]` | The latest scheduled run of that workflow on `main` failed: [what to do](../docs/reference/ci-and-merging.md#red-scheduled-runs). Once, also across restarts; a workflow with the line `# pr-shepherd: say every red run` is said again for each newer red scheduled run |
| `SCHEDULED-OK <workflow> <run url>` | A newer scheduled run, or one started by hand on `main`, passed. Nothing to do |
| `SCHEDULED-RED <repository> <workflow> <run url>[ (...)]` | A scheduled run of a client workflow (`Majik-Gaming/majik.client`: `ui-scenarios.yml`, `whole-game-sweeps.yml`, `preview-sweep.yml`, and any other that has a scheduled run) failed. Once, also across restarts, and not again while it stays red. One renamed or deleted while red gets no `SCHEDULED-OK` |
| `SCHEDULED-OK <repository> <workflow> <run url>` | That workflow passed again: a scheduled run, or one started by hand on its `main`. Nothing to do |
| `ERROR <what>` | GitHub cannot be read or the list has an invalid entry. `GitHub still refuses (<resource>) after the waits; stopping the shepherd` ends the loop (exit 3): see [Refusals](#refusals-from-github-are-a-pause) |
| `OK <what>` | It reads again |
| `STOPPED (exit <n>)` | The loop ended. Exit 3 indicates refusals that went on after the waits, or a startup error. Read the preceding error before restarting |

**Scheduled workflows of `main`.** A loop on the default repository (not `--once` or `--dry-run`) covers the workflows in
`.github/workflows/` beside the script (read each time, so it is as current as that checkout) whose `on:` holds `schedule`.
It makes at most one REST call in 15 minutes for all of them (`pr-shepherd-scheduled.py`): the scheduled runs of `main`; the runs
started by hand, before a red is said and while one stands; and the log archive of a run that just went red. A red is
therefore said up to 45 minutes after the run ends (15 more for each other workflow that went red with it). A short
refusal pauses the loop like any other; a used-up REST quota only puts these reads off, because merges use GraphQL. The
record is `scheduled.json` in the watcher's folder.

The client's runs are read the same way, from the listing alone (there is no checkout of the client), with at most one REST
call in 30 minutes, so a red is said up to 90 minutes after the run ends (later when several are red at once). The record is
`scheduled-client.json`.

**A report that runs after CI.** A workflow of `main` with a `schedule` trigger and the line
`# pr-shepherd: say its runs after CI` (`ci-slow-legs.yml`) also has its `workflow_run` runs read, by one more REST call at
most every 30 minutes. They count as its scheduled runs, so it is said by the same `SCHEDULED-RED` and `SCHEDULED-OK` events,
up to an hour after the run ends. Each job newly over 70% of its limit is named in the `SCHEDULED-RED` line, also while the
report stays red: once said, its newest log is read by one more REST call at most once an hour.

**Drafts** (`Majik-Gaming/majik.project#203`) are their builder's: never labelled or commented on, and refreshed only when they
conflict with `main` (above).
Every open draft is read. A draft with successful `build-test` and `dco`, all other checks successful, neutral or
skipped, and GitHub reporting `MERGEABLE` with no conflict gets `READY` once per head. The `needs-agent` label
or a review-start comment (beginning `<!-- review:start -->`) suppresses the event.
If the required checks passed on the current head but the draft conflicts with `main`, the first pass that sees
the conflict wakes the session so the builder can refresh. The wake is recorded once per head across restarts.
The shepherd waits for a scheduled pass to confirm mergeability before reporting `READY`.
Other red or conflicted drafts without `needs-agent` wake once per head after `--quiet-after` minutes without a
new commit or comment, unless the failing client contract has its own wake. The shepherd never marks a draft ready.

<a id="builder-at-work"></a>**A builder at work.** A builder opens its draft early with `<!-- builder:working -->` in
the first line of its text and takes the line out when it is done. A draft with the line gets no `READY`, `RED` or
`DRAFT-RED` line. The watcher records none of those events while the line stands. Once the line is gone, it reports
the head as soon as the usual conditions are met, including a head whose checks finished earlier. A red draft's
quiet time starts when the watcher first sees it red without the line. `HUNG`, the conflict refresh, `needs-agent`
and `hold` are unchanged. Three hours after the head commit a draft that still has the line wakes the session once
for that head, so that a builder that died is noticed.

<a id="hung-checks"></a>**Hung checks.** When at most three checks on the head are unfinished, the watcher compares
each running job's `startedAt` with its time limit in the local workflows (20 minutes for an unknown check).
It reports `HUNG` once per overdue job attempt, even across restarts. A rerun gets its own timer.
This includes drafts and held heads. It skips incomplete check lists, pull requests labelled `needs-agent`
and queued pull requests. Merge groups run on a separate commit. The watcher uses the open-list query
and makes no extra GitHub calls for this event.

<a id="red-drafts"></a>**Failed required checks** (#6369, #6394) get one `RED` event per head on drafts, on held pull
requests (`hold` pauses the active watch above, also for one selected for it) and on pull requests outside that watch.
The event uses the batched open-list read and makes no writes to GitHub.

- **What counts:** a failed job from the latest CI run or a failed `dco` on the head read by the poll (failure, time-out
  or start-up failure). Cancelled checks and failures from cancelled workflows are ignored. A `build-test`
  from before a job was re-run does not count while that job is running or after it completes.
- **When:** on the first poll where every current check, including `build-test` and `dco`, has finished, or at least
  10 minutes have passed since the first current failure. A re-run that clears a failure before the poll prevents
  that failure from being reported. A re-run that fails starts a new timer for that job.
- **What is listed:** the failed required checks, and `client-contract` if it failed too. A head red only for
  `client-contract` keeps its own `WAKE` and gets no `RED`.
- `needs-agent` suppresses it (said when the label goes, if the head is still red). `hold`, a conflict with `main` and
  an approval do not. A new push re-arms it, the watcher's own refresh included.
- A pull request out of draft without `hold` that the active watch selects (auto-merge, queue, `shepherd`, a drop, a
  number or `--wake-on-merge`) uses the handling in the table above.
- An approved head whose `NOT-ENQUEUED` line names the failed checks gets that line and no `RED`.

**Reviewers** (`Majik-Gaming/majik.project#204`).

- **The shepherd never adds `hold`.** `hold` stays a person's or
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
  The shepherd uses that response to emit `READY`. On a GitHub refusal it pauses and reads again (below).

### Refusals from GitHub are a pause

One login serves every agent and the watcher, so GitHub may refuse a call (a rate limit) while the watcher
works. A refusal is a pause, not a stop (`Majik-Gaming/majik#6170`):

- The loop waits for the time GitHub states in the refused response: its `retry-after`, else the reset of the exhausted
  counter measured against that response's own `Date` header (never the local clock). With no stated time it waits
  60 s, doubling to 900 s. The server delay is clamped to 5 through 3660 seconds. The loop also respects the
  poll interval, so a 42-second delay still waits at least 90 seconds before reading again. The watcher writes
  one `PAUSED` event and one `RESUMED` after both reads work. A restart waits out the rest of a pause.
- It stops (`ERROR`, exit 3) only when refusals go on after 3 full stated waits, or 6 in a row with no stated time.
  A successful read alone does not reset the count if the write keeps failing with a refusal.
  `--once` exits 3 without waiting and reports the next allowed read, including during a saved pause.
- A refusal is read from the response, never searched for in pull request text (`#6162`): an error of type
  `RATE_LIMIT` or code `graphql_rate_limit`, a message that starts `API rate limit exceeded` (or `already exceeded`),
  or, for a failed call, status 403 or 429 with `retry-after` or `x-ratelimit-remaining: 0`, or a line of `gh`'s own
  output that starts `gh:`, `GraphQL:` or `HTTP` and says so. The headers of each refusal are appended to
  `DIR/logs/rate-limit.log` (time, call, status, the `x-ratelimit-*` values, `retry-after`, the request id, the error
  type and the fixed diagnostic phrase). It omits the account ID and free-form text, and keeps one previous file
  when the log reaches 1 MiB.
- After a successful enqueue or label addition, the watcher records the outstanding `hold` removal or comment in
  `DIR/owed/<pr>-<hold|comment>` before trying it. On a later complete poll it checks the first write's state
  record, repository, head, review, labels and history again. A changed or closed PR, a missing first write,
  a comment already present, or a record older than six hours cancels the outstanding write. A targeted pass
  leaves unrelated records alone. A failed replay other than a refusal or 404 raises `ERROR` for manual follow-up.
- `--dry-run` prints what a pass costs GitHub (`points: open list <n> (<p> pages), lookup <n>; <t> a pass, about <h> an hour`).
  Each open PR is read once per pass, 25 per request. For example, 26 open PRs take two requests where a page
  of 50 took one. The points total adds the reported costs of all pages and any tracked-number lookup.

### Approved heads

A Claude or Codex reviewer who pushes a fix and cannot wait for CI can authorize the
watcher to enqueue that exact head (`majik.project#220`). Keep `hold` on through review.
Finish any refreshes and pushes, review the resulting head and get its SHA with
`git rev-parse HEAD`. Post a fresh verdict with
`gh pr comment <N> -R Majik-Gaming/majik --body-file <file>` and leave `hold` on.

- The first line must be exactly `<!-- review:approved <40-hex head sha> -->` with the
  full SHA in either case, starting in column one. Put the verdict on subsequent lines.
  Include just one marker. The most recent qualifying `<!-- review:start -->` comment
  resets the review. The last matching verdict after it takes precedence.
- Both PR comments must be unedited, unminimized, in the last 100, by the same OWNER,
  MEMBER or COLLABORATOR. The approval must have a later creation time than the start.
  The PR body, inline reviews, quotations and code blocks do not count. A shared login
  does not identify an agent. Builders must never post either record.
- The poll reads the comments, labels and timeline in the same query. The approval must
  match the head (or the head it was carried from, below) and must not predate that commit. Its creation time must strictly follow
  any queue removal, head force push or restoration, reopening, base change and
  ready-for-review event. Even a force push back to an approved SHA requires another approval.
- A `hold` that was on before the approval is the review's own and does not stop it. A `hold`
  put on after the approval does: the watcher leaves it on and says so. Remove it, or approve
  again, to let the pull request go.
- Only same-repository PRs targeting the enabled `main` queue in `Majik-Gaming/majik`
  qualify. The PR must be out of draft and `MERGEABLE` without conflict. All labels must
  fit the poll. There must be no `needs-agent`, auto-merge request or queue entry.
- The complete check list must belong to this head. `build-test` and `dco` must report
  successful check runs and `client-contract` must report. All other check runs, including
  the contract, must succeed, be neutral or be skipped. Commit statuses must succeed.
  Running checks, missing expected results, incomplete checks and unknown mergeability
  wait for another pass. Terminal failures, including cancellations, are reported.

The watcher runs `gh pr merge <N> -R Majik-Gaming/majik --squash --auto --match-head-commit <sha>`.
Only a successful command allows removal of `hold`. The SHA guards against a racing push.
The other conditions reflect the poll snapshot, so approved heads are handled before
any refresh of the same pass. To withdraw before enqueue, put `hold` on again (remove it
first if it is on) or apply `needs-agent`, and check the queue separately. Changing a
comment cannot undo an issued merge request.

The loop writes `ENQUEUED` once per PR and SHA on success, including any problem removing
`hold`. A refusal writes `NOT-ENQUEUED` once per head and reason, and again for each later
queue removal. It is also said when an enqueued head has neither a queue entry nor
auto-merge after 5 minutes, when a head enqueued before is approved again (enqueue that one
by hand), and when an approved head without `hold` still waits after an hour. If older comments are
unavailable, check the review and post fresh records if needed. A refusal from GitHub
pauses the watcher. It rechecks any outstanding `hold` removal after the pause without a second merge call. Other failures get at most three attempts per head, five minutes apart. This
budget and successful enqueues survive normal state pruning and restarts. The watcher
skips automatic drop refreshes even after removing `hold`, and answers one kind of drop itself.

**The workflow's table merge keeps the approval.** When main moves into a table-only conflict,
[`merge-rows.yml`](../.github/workflows/merge-rows.yml) merges main into the pull request, and the
head changes although no person changed anything. The watcher carries the approval to that head
only if all of this holds; anything else, or anything it cannot read, is `NOT-ENQUEUED` and needs a
new review:

- GitHub reports `github-actions[bot]` as the head's author and committer. This is an extra check
  and no proof: both can be forged.
- [`pr-shepherd-carry.py`](pr-shepherd-carry.py) proves the content. The head has two parents, the
  approved head first and a commit of `main` second. It fetches both, merges them again with the
  watcher's row driver and main's attributes in a bare repository of its own (`DIR/carry.git`), and
  gets the head's tree.
- Only row tables (`merge=majik-rows`) conflicted. No row, by its key, was changed, added or
  removed on both sides, not even alike, and no catalog family's facts changed on both sides.
- The main it brought in changes no `.gitattributes`, `merge-rows.py`, `card_records.py`, `generated-tables.tsv`,
  `merge-rows.yml`, `merge-rows-branches.py`, `pr-refresh.sh` or `pr-shepherd*`.
- No review started since the approval, edited or not, and no force push, restore, reopening, base
  change, ready event or queue removal happened since it, but for one removal for `merge_conflict`
  older than the head commit.
- Everything else an enqueue needs, on the new head: green checks, `MERGEABLE`, no new `hold`, no
  `needs-agent`, an unedited start and approval.

One merge only. A second one has the first merge, not the approved head, as its first parent: GitHub's
account is read for the head alone, and one level keeps the proof next to what the reviewer saw. The
watcher writes one comment with both heads and main's commit before the merge call (no comment, no
enqueue), and the `ENQUEUED` event says `approved head <sha> carried to <sha>`. The comment is no
approval record. The merge queue tests the result again.

**A drop on a slow runner alone.** When the queue removed an approved head for failed checks
or a timeout, the watcher reads that queue run. It enqueues the same head once more, with an
`ENQUEUED` event naming the run and the legs, only if all of this holds:

- every job that failed or was cancelled (`build-test` aside) has the time-limit annotation
  (GitHub's, or a guards leg's own deadline), and no other step of a cancelled job failed;
- each such job's log was read as far as the line that ended the job (the runner's cancellation,
  or a guards leg's deadline) and names no failed or unfinished test (an xunit failure,
  `Test Run Aborted`, `UNFINISHED-RUN`, or a `FAIL` / `not ok` line of a script suite);
- no other workflow of that queue entry failed;
- the head, the approval and the labels are as an enqueue needs them, the removal is less than 6
  hours old, and it is the first drop of that head: by the state file and by GitHub's list of
  removals since the head commit, so a lost state file does not allow another try.

Anything else is `NOT-ENQUEUED` with what was found (`not enqueued again: ...`), judged once
for the removal. A head is enqueued again once only: the next drop is reported. Check the
removal and the failed run before retrying by hand. The reads (the list of queue runs, the
jobs of one run, and annotations and log for each cut job) happen only for such a drop.
`--dry-run` makes no GitHub writes and records no decisions.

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
`wake-on-merge`, `state`, `lock`, `pid`, `refreshing/`, `pruning`, `owed/` and `logs/` (with `rate-limit.log`). The first start in the default directory
copies the state file of the older script (`$TMPDIR/pr-shepherd-state-<repo>`).

**Restarting.** A repository and state directory each allow one writer at a time. A second `--loop` or `--once` exits 4. Use the same `TMPDIR` for starts of the same watch. After the script changes,
run `tools/pr-shepherd.sh --restart` (in the background, like `--loop`); to end it, `--stop`. Both,
and SIGTERM or SIGINT, let a running prune and a running `pr-refresh.sh` finish, and act on its answer, first. `--stop` and `--restart`
signal only the process whose lock guard holds the directory's lock (the id in `pid` is used again), for a loop of any version.
When the lock is held and that process cannot be told, they signal nothing and exit 4 after 30 tries. A loop whose lock guard
has ended no longer owns the directory: it writes `ERROR` and exits 3. A loop that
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

Tests: `tools/pr-shepherd.tests.sh` (canned answers; no network). CI runs it in
`script-suites (shepherd)`, a job with no engine build (#6130).
