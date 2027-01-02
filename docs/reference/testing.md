# Testing

The test projects, the commands, the harness and the rules for tests. The rules an agent must follow are in `CLAUDE.md`; this file is the detail. Edit this file, not `CLAUDE.md`, when a change alters what it says.

## Commands

```bash
tools/test-slot.sh -- dotnet build Majik.Core.Tests   # the smallest build for what you run; see "Builds"
tools/test-slot.sh --guards                # every guard and inventory test; CI runs it in legs, locally to diagnose
tools/test-slot.sh --guards --project Majik.Core.Api.Tests --shard families   # one CI leg
tools/test-slot.sh --full "why every test must run here" -- dotnet test Majik.sln -m:1
tools/test-slot.sh --full "why every test must run here" -- dotnet test Majik.Core.Tests/Majik.Core.Tests.csproj
tools/test-slot.sh -- dotnet test Majik.Bot.Tests
tools/test-slot.sh -- dotnet test Majik.Core.Tests --filter "FullyQualifiedName~StateBasedActionsTests.LegendRule"
tools/test-slot.sh -- dotnet test Majik.Core.Tests --filter "FullyQualifiedName=Majik.Core.Tests.Rules.LegendRuleTests.LegendRule_AppliesOnlyToCreaturesAndPlaneswalkers"

# Opt-in deck soak (not in CI): 200 seeded games per validated deck; returns at once without the variable
MAJIK_DECK_SOAK=1 tools/test-slot.sh -Timeout 6h -- dotnet test Majik.Bot.Tests -c Release --filter "Category=DeckSoak"

# Bot games over every playable card (nightly on GitHub; needs a built tree), see "Bot games over the card pool"
tools/bot-play.sh run 1 bot-play
tools/bot-play.sh replay <case file | run id and case number>

# Opt-in benchmarks (not in CI): time limits hold only with the variable
MAJIK_BENCHMARKS=1 tools/test-slot.sh -- dotnet test Majik.Core.Tests -c Release --filter "Category=Benchmark"

dotnet run --project Majik.Console -- export-modern-cards <path-to-scryfall-bulk-file>

# Shell test suites and script self-tests start no testhost: a light slot
tools/test-slot.sh --light -- tools/pr-shepherd.tests.sh
tools/test-slot.sh --light -- tools/pr-refresh.tests.sh

# Tests of the wrapper itself (Windows, about nine minutes; "-Part 1" or "-Part 2" runs one CI leg's half)
tools/test-slot.sh --light -- pwsh -NoProfile -File tools/test-slot.tests.ps1
```

## Guards

The trusted game-copy guard sets every discovered card, player and object-state field and
checks its value in a game copy. Add an unsupported value type under
`Majik.Core.Tests/Simulation/FieldValues/` as a `FieldValue<T>`. A mutable value should
exercise its state and its links to the game. Fields the copier intentionally does not carry
use `NotCopied` at the declaration, with a reason. A lazy value also names the property
that rebuilds it. A collection is filled with two different entries, so a copy that drops or
reorders one fails. A state object that a copier writes out member by member (`VentureState`,
`CounterCollection`) is listed in `CopyFields.CopiedByHand`, and then each of its own fields
is checked; one that is not listed fails. `ObjectStateClassificationTests` covers what survives a zone change
(CR 400.7).

An explicit stack supplied to a sandbox is restored into the stack its driver reads. Tests can inspect spell
shells and `State.StackCopyIssues` in source order, including omitted entries carried into a child copy.
`Driver` and `ResumeAsync` reject an incomplete copy made from a supplied stack before play. A triggered ability a copy
cannot carry is never dropped without a report (#6048): one on the stack is a `StackCopyIssue` (also on the null-stack
route, where `State.Stack` stays null); one waiting for the stack, being put on it (reported once, naming the firing the
operation was at) or resolving is a `State.OccurrenceIssues` row (`TriggerOccurrenceIssue`). `State.IsComplete` is true only
with neither. Both reports are kept on the copy's own stack and trigger manager, so a copy of a copy carries them at their
original ordinals. The null-stack route (the bot's search) returns its driver and leaves reading the report before play to the
caller (#5533). The null-stack behavior still carries inherent rules firings and program-built firings from seated games. A program (`TriggerProgram`) is the keyword and number of a builder in `KeywordTriggers` or the frame of a definition card's triggered ability (`TriggeredAbilityDef`); the copy builds the same ability again over its own bearer and seats, with the identity, controller and (for a stacked firing) held targets the firing had, and a firing whose ability holds more than its program does (a prompt, a limit, a stack operand) is reported instead.

**Which tests to run** is printed by `tools/covering-tests.sh` from the rows of `tools/covering-tests.tsv` and `tools/covering-tests/*.tsv`. A new row goes in a new file of that folder, `<your branch>.tsv`; the old file takes none, and `tools/covering-tests.sh --move-rows` moves rows added there ([how](../../tools/README.md#covering-testssh)).

**When a card file changed**, it also prints `tools/card-guards.sh`: the per-card guards, the family tests and the tests that name a changed card, over only those cards, run after a build ([how](../../tools/README.md#card-guardssh)). CI still runs every card.
It reads the family classes with a per-card check (`ReleaseCohortFiltered`) from the sources; an `@cards` row adds one other test class, never a namespace.
The card run prints the number of discovered cases per project before execution and defaults to a 2,000-case limit (`--max-cases N` overrides it).

**Local builds skip analyzers and code-style rules** (`Directory.Build.props`), which costs 43-47% less compiler CPU. Source generators run and compiler warnings stay errors. CI builds with everything on (`GITHUB_ACTIONS` or `ContinuousIntegrationBuild`), except in the legs that only run tests, which set `MajikSkipAnalyzers`: the `guards-other` leg of `bot-server-gate` analyzes the whole solution and checks its banned-API reports in Debug. The `tests` leg still compiles the whole solution in Release. Nothing analyzes code that only a Release build compiles (the `#else` of `#if DEBUG`, `#if !DEBUG`), so `scripts/ci-shard.py --self-test` refuses anything but a literal there. No build file may set it. Before a push run `tools/full-check.sh [<base>]`: it builds each project whose code differs from `origin/main` (or `<base>`) with the analyzers on, and the whole solution when the analyzers, a props file or the solution changed. It does not analyze an unchanged project that depends on a changed one; CI does. `-p:MajikFullBuild=true` turns everything on for one build. The first build with analyzers after a build without them recompiles what it builds, once. Type a checkout's path in the case its folders have on disk: on Windows, building it as `c:\projects` and then as `C:\Projects` recompiles everything.

`tools/full-check.sh` prints the guards it selects from the changed paths. A change under `Majik.Core`, `Majik.Core.Api.Tests` or `Majik.TestSupport` checks `[OwnCardRows]`, adds the guard trait check for Api test or test-support code, and selects the Saga entry, power and toughness, tap cost, catalog and mutation count checks according to the card, family and proof files changed. The Api run also checks mana value and battlefield reads when their source changes, and rule citations when code, documentation or data the citation guards scan changes.

The Core run checks the order and keys of the exception lists when a registered list or `scripts/generated-tables.tsv` changes, and checks seat wrappers when a changed C# file names `IPlayerAgent`. The Server run checks the OpenAPI snapshot when a server file, the snapshot or its test, an Api DTO, command, prompt or event payload, or `BotDecision` changes. The three test projects run in sequence through the slot wrapper and report failures together. `tools/full-check.tests.sh` verifies that the sources declare the selected tests. CI runs the full guard sweep.

For changed projects in the solution, the check takes one build slot. It builds
their references and the guard project in the same solution graph. Each changed
project must produce a fresh compiler diagnostics log with analyzers enabled
before the check runs the guards on the graph's output. The temporary filter
and logs live under the worktree's `obj/` for the duration of the check. Linked
scripts, standalone projects and SDKs outside .NET 10 use individual builds.
Analyzer and build configuration changes still check the whole solution.

After releasing a batch, run [`tools/release-cohort.sh`](generated-tables.md#release-inventories) before the pre-push check. It
refreshes the changed cards' inventories and runs their printed characteristics and casting-cost games, whole-card games at two
and four seats, factory build and entry/leave checks, generated-definition checks, and per-card line-family proof rows and scenarios. It reports
a check with no matching card and fails if a declared test produces no result. CI still runs the full suites.

The cohort compares complete records with their named deck builds and checks the unread-keyword inventory for the
release. It also reads the `@cards` rows in the covering-test tables whose recorded filtered time is at most three
seconds. If a class declares per-card checks, the cohort selects those methods. Otherwise it selects the class.

Declare a per-card release check with `[Trait("ReleaseCohortFiltered", "check")]`. Put the card name first in a
`[ReleaseCardTheory]` row, or use `[SlicedTheory(CardRows = true)]` for a large API theory. A check with its own loop selects
its rows with `CardFilter.ForReleaseChecks()` and reports an empty selection. `tools/release-cohort.sh --check` verifies the
inventory writers without building, and warns about a card theory it recognises that lacks either declaration; the command
runs that theory all the same. It recognises the two row attributes above and, under `Majik.Core.Api.Tests/Families/`, a
theory fed by one of the family row sources (`FAMILY_ROW_SOURCE` in `scripts/release-cohort.py`) or a `[ProvesFamily]`
sweep. A theory over cards of another shape is not seen: declare it by hand.

**CI is the pre-push guard run** (owner, 2026-12-14; `Majik-Gaming/majik.project#203`): run the tests of your change, push to a draft pull request, and take a green head as the evidence. The `bot-server-gate (guards-*)` legs together run `tools/test-slot.sh --guards` in the Debug configuration on every pull request head and merge queue entry, and `build-test` needs every one of them (#5217). A push to `main` of a commit the queue passed does not repeat them ([what a run runs](ci-and-merging.md#what-a-run-runs)). The sweep runs in separate jobs to stay within their build and test deadlines (#6058). Each leg takes `--project <Name>` (repeatable) and, for a project that `scripts/ci-shards.json` splits, `--shard <name>` (several with commas between: the Core guards take three legs this way), and the `guards` field of its matrix entry in `ci.yml` says which. A shard that is too long for one guards leg is split under `_guard_splits` in the same file (`families` takes four legs); `api-tests` still runs it whole. `scripts/ci-shard.py --self-test` fails when a test project, or a shard of one, is in no guards leg or in two, so no guard class can fall out of the sweep; add a leg when you add a test project. The Core and Api guard classes run nowhere else in CI: the `core-tests` and `api-tests` legs filter `Category!=Guard`, so each test of those projects runs once per head (the same self-test checks it), and the guard legs also publish the rules map changes and the catalog evidence. CI builds the guard legs `--configuration Debug -p:Optimize=true`: `#if DEBUG` code is in (an event handler's unsunk exception is rethrown), and the code is optimized. A leg stops its own run 2 minutes before its limit and says TIMED OUT in the job summary; a timeout is not a test failure. On a Linux runner the script takes no slot. It runs on Linux, so it does not show a failure that only Windows has. Run it locally to diagnose a failure of that job. Filtered runs of the classes you touched miss the guard and inventory tests, which sit elsewhere and list every field, static, claimed line, banned API and card of a class. The command builds the solution, then waits for one test slot and runs every `[Trait("Category", "Guard")]` class of each test project in turn inside it (one wait, not one per project; #5245). Measured on a quiet machine (8 cores, 16 threads; 2026-12-09): build 1 minute from clean, tests 2 minutes (3 minutes 4 seconds before #5245); it takes longer when other agents work or all slots are busy (`--no-build` after a build of your own). A guard that plays or binds every card of the pool does its cards through `GuardSweep.SelectAsync` (`Majik.TestSupport`), which spreads them over a few threads and returns the results in order, so one class is not the longest chain of the run. It does not replace the tests of your change, and CI stays the full-suite evidence. A new guard class carries the trait: `GuardTraitTests` in each test project fails on a class that is named like a guard, keeps an exception list, or reads a whole assembly, the repository, the card pool or a baseline without it (the rule is in `Majik.TestSupport/GuardClasses.cs`; `[Trait("NotAGuard", "why")]` for a class that is not one).

`--guards` requires Python 3.7 or newer on PATH as `python` or `python3`. It runs `scripts/merge-rows.py --self-test` before building or taking a slot, including with `--no-build`. The self-test checks the merge rules and that the registered row-merge tables have matching `.gitattributes` entries.

### Checks outside the guard sweep

| Check | Why CI runs it separately |
| --- | --- |
| `scripts/banned-api-baseline.py --check` | Checks uses against their allowances using reports from a build with `-p:BannedApiReport=true`. The ordinary build also rejects uses above the baseline. |
| `tools/pr-refresh.tests.sh` | Exercises PR refresh and generator wiring against throwaway repositories. Its Git fixture suite can take several minutes on Windows. |
| `tools/pr-shepherd.tests.sh` | Exercises PR and merge-queue decisions against canned GitHub responses. These fixtures cover the shepherd and its workflow assumptions. |
| `dotnet run --project scripts/codemod --configuration Release -- --self-test` | Builds the separate codemod project and checks its rewrite fixtures. Run it locally when changing the codemod harness or a rewrite. |
| `scripts/ci-shard.py --self-test` | Validates namespace assignment and workflow timeouts for the GitHub Actions matrix, and that every guard project and shard is in exactly one guards leg (#6058). Each guards leg adds `Category=Guard&` to its shard's filter. |
| `scripts/ci-plan.py --self-test` | Which jobs a run needs, the files that bring the Windows legs onto a pull request, the caches a `main` push keeps, and `build-test`'s verdict (run where bash has `jq`: CI's Linux legs). |
| `scripts/ci-job-summary.py --self-test`, `scripts/ci-slow-legs.py --self-test` | The `build-test` summary's time-limit verdicts, and the read-only over-70% report, on canned data (#6111). |
| Allocation checks under `[OptimizedBuildFact]` | A Debug build makes every async method's state machine a class, so an engine path that completes at once still allocates. These checks are skipped there and run in a Release build: CI, `tools/test-remote.sh`, or locally with `--configuration Release`. |
| DCO sign-off check | Checks the exact commit range from the GitHub pull-request event. |
| Required `build-test` check | Aggregates the GitHub Actions results for the core, API, bot, server and guards jobs. |
| Client contract workflow | Builds and tests a separate checkout of the client at its current `main`. Its reporting script, `scripts/ci-client-contract.sh`, uses that commit's GitHub checks to help diagnose failures. |

The target-filter scanner and built-in deck coverage also run under `--guards`. CI gives them dedicated steps to make their detailed output easier to find. `scripts/ci-job-summary.py` reports job timing and slow test classes from CI artifacts.

<a id="builds"></a>
## Builds

A proof-only edit compiles `Majik.DefinitionPack`. The engine and tests reuse their
compiled code and copy the updated resource assembly to their output directories.
The no-build checks detect earlier-timestamp replacements as well as additions and deletions.

Every local build goes through the wrapper: `tools/test-slot.sh -- dotnet build <project>` (PowerShell: `tools/test-slot.ps1`). `dotnet build`, `publish`, `pack` and `msbuild` take a **build slot** by themselves: a class of their own, 3 on this machine (`MAJIK_TEST_SLOTS_BUILD` or `-Slots` changes it), apart from the three test slots. Without the limit, six builds at once held the CPU at 98% and slowed every build and test beside them (measured 2026-12-24 on 16 logical processors with other agents running: one, two, three and four builds of the engine test project at once took 69, 96, 137 and 224 s: 69, 48, 46 and 56 s for each build, so three is the lowest).

- `--guards`, `tools/full-check.sh`, `tools/catalog.sh`, `tools/rules-map.sh`, `tools/lower-ratchets.sh`, `tools/pr-refresh.sh`, the Commander audit, acceptance and status-refresh scripts and `scripts/banned-api-baseline.py` take it by themselves. In GitHub Actions, and in the bash wrapper off Windows, a build runs directly; off Windows so does a `dotnet test --no-build`, with no limit on how many run at once.
- A build asked for by a run that holds a test slot starts at once, in that slot. Otherwise a test holder waiting for a build and a build holder waiting for a test would wait for ever.
- A killed or crashed build frees its slot, as a test run does. A build stops after 30 minutes unless `-Timeout` says otherwise.
- **A build with nothing to do still waits for a slot**: the wrapper cannot tell without building. When three long builds run, a 6 second one waits until the first of them ends: a minute or two at the measured times, at most the 30 minute limit, and waiters are not served in order. Build once after a change, then use `--no-build`.
- `dotnet run` and a `dotnet test` without `--no-build` build too, and take no build slot. Build first, then run with `--no-build`.

Local Windows builds use a per-user copy of the selected SDK's Roslyn toolset, kept in `%LOCALAPPDATA%\majik\compiler`. Its shared compiler has a 12 GiB managed heap limit so retained compilations cannot keep growing through a busy day; its private memory can be somewhat above the limit. The configuration applies each time Roslyn starts the server, including after an idle shutdown.

At the limit, the server reports `OutOfMemoryException` or ends, and the build compiles again in a compiler of its own, without a limit; only a detailed log says so. A source generator or analyzer that runs out instead fails the build with `CS8785` or `AD0001` naming that exception: build again.

The toolset has its own server pipe, so the installed SDK's server is a second process and has no limit. Checkouts from before this change, a `dotnet test` or `dotnet run` that builds, and builds outside the wrapper still use it. It exits after ten minutes without one.

MSBuild, tests, games, hosted builds, and builds that explicitly select a compiler or pipe use their usual settings. Local Windows slot jobs run below normal priority, including compiler servers that keep running after a build.

The smallest build for each purpose (a project builds everything it references):

| You will run | Build |
| --- | --- |
| Engine tests | `Majik.Core.Tests` |
| Facade tests, the catalog, the rules map, card families | `Majik.Core.Api.Tests` |
| Bot tests, `tools/bot-play.sh` | `Majik.Bot.Tests` (and `Majik.Bot.Tests.Integration` for its tests) |
| Server contract tests | `Majik.Server.Tests` |
| `Majik.Console` commands (`replace-factories`, `generate-definitions`, the card export), then `dotnet run --project Majik.Console --no-build -- ...` | `Majik.Console` |
| `tools/card-guards.sh` | the projects its refusal names |
| `--guards --project <Name>` | nothing: it builds that project itself |

`Majik.sln` is for what reads every project: `--guards` without `--project`, `tools/lower-ratchets.sh` and `banned-api-baseline.py` (with `--no-incremental`, so the analyzers report every use) and `tools/full-check.sh` when analyzers, a props file or the solution changed. Those keep it.

Ordinary local builds omit the Git revision from assembly versions and Source Link, including
full-check, focus builds and release cohorts. GitHub Actions and `ContinuousIntegrationBuild` keep
it. For a local build that must identify its revision, pass `-p:MajikStampCommit=true` to the build.
The Commander audit and acceptance launchers and the status refresh build set this property.
Use it when running `CommanderAuditCommandTests` to exercise the stamped console, or when keeping
commit-tagged evidence from `CommanderFullGameGateTests` or `BotPlayTests`.

### Focused test builds

While you build a change, this is the default: build and run only the test
classes you are working on. Pass class names, qualified names or quoted globs to
the command, from Git Bash.

```bash
tools/focus-build.sh Majik.Core.Api.Tests LookAndDistributeInAGameTests 'LookAndDistribute*Game'
```

The command includes dependencies and project-wide setup, builds referenced
projects as usual, then runs the selected classes through the slot wrapper.
Its test assembly lives under `bin/focus/` with its own `obj/focus/` state.
It reports omitted test declarations and rejects guards, repository or assembly
sweeps, and selections without results.

A focused run does not prove that the whole project compiles, that any other
class passes, or that a guard passes. A class that reads its own assembly, or
that only inherits its tests, needs the whole build. Before pushing, use the
whole build, the checks required for your change, and `tools/full-check.sh`.
Use those results as pull request evidence.

Each list of files keeps its own folder under the project's `bin/focus/` and
`obj/focus/` (65 MB or more). Removing the worktree removes them.

## The slot wrapper

Every local test run goes through `tools/test-slot.sh` (Git Bash) or `tools/test-slot.ps1` (PowerShell). The machine can run at most three normal slots at once. `MAJIK_TEST_SLOTS` can lower that ceiling, and `-Slots` can request a lower count for one invocation. The wrapper waits for a free slot. Use the tool's background mode when a run might wait past its foreground timeout.

A solution can start a testhost per test project. For a direct `dotnet test` against a `.sln`, `.slnx`, `.slnf`, or directory containing one, pass `-m:1` or its MSBuild equivalent before the `--` that introduces run settings. This includes the current directory when no input is named. The wrapper rejects conflicting parallelism or response files before taking a slot. Name one project file or its directory to run a single project.

A wrapped run ends everything it started, and stops when the shell that called it exits (#5244). For a long run use your tool's background mode, which keeps that shell waiting; never detach the wrapper with `&`, `nohup` or `Start-Process`.

On Windows, either wrapper runs a `.sh` command with Git Bash and returns the script's exit code. Git for Windows must be on `PATH`.

### Whole runs of the large suites

A `dotnet test` without `--filter` that would run all of `Majik.Core.Tests` or `Majik.Core.Api.Tests` is refused with exit **2** before it joins the slot queue: an accidental full run holds a shared slot for a long time. This covers a project, its directory or assembly, a solution or solution filter that lists one, and the current directory when no input is named. CI is the full run, so a local one is for diagnosis. A deliberate one gives its reason before `--`, and the wrapper prints it on stderr:

```bash
tools/test-slot.sh --full "guards-api leg fails only as a whole suite" -- dotnet test Majik.Core.Api.Tests --no-build
```

In PowerShell, `tools/test-slot.ps1` takes `--full "<reason>"` or `-Full:"<reason>"`. An empty reason is refused. `--list-tests`, `--guards` and its shards, and the other test projects need no reason for a whole run. The filter is `dotnet test`'s own `--filter`, or the `<RunConfiguration><TestCaseFilter>` of a run settings file passed with `--settings` (for one too long for a command line: Git Bash started by a Windows program cuts a `--filter` with a space, `(` or `*` in it at 8,186 characters); one after `--` is not read. `dotnet vstest` and a `dotnet test` handed to a shell are not checked. A checkout whose wrapper has no `--full` fails on the option; merge `main` into it.

For `Majik.Core.Tests`, `Majik.Core.Api.Tests` and `Majik.Bot.Tests`, a local filter that selects more than 2,000 known cases is refused with exit **2** before joining the queue. `MAJIK_TEST_SLOT_MAX_FILTERED` sets the limit. Complete local runs that select entire methods teach their case counts across builds and checkouts, including runs with `--full` and the named guard sweep. Counts expire after 14 days. The wrapper only sums methods whose names satisfy the [VSTest filter](https://github.com/microsoft/vstest/blob/main/docs/filter.md) with certainty. Trait and display-name conditions contribute no matches of their own. A filter with no known count runs as usual. Narrow a wide filter to a class or use `tools/focus-build.sh` or `tools/covering-tests.sh`. CI and commands with `--full "<reason>"` skip the size check.

### Light runs

A run that starts no test host (the `pr-shepherd` and `pr-refresh` suites, script self-tests) takes `--light` (#6286). Light slots are a second class with their own count (4; `-Slots` or `MAJIK_TEST_SLOTS_LIGHT`), so a light run never leaves fewer slots for `dotnet test`, and both wrappers share them as they share the normal ones. The limit of 3 test runs is unchanged, and `--light` does not get round it:

- the wrapper refuses it (exit 2) for `dotnet test`, `dotnet vstest`, a `VSTest` build target and a shell handed one of those as text;
- on Windows, both wrappers stop a `--light` run with exit 2 when its job starts a test host outside a normal slot, including `testhost.dll` under `dotnet.exe`;
- a normal call made inside a light run takes a normal slot of its own. A call made inside a normal run, light or not, runs in the slot that run holds.

Both wrappers on Windows fail direct `dotnet test` and `dotnet vstest` runs that execute zero tests across the whole invocation, except for discovery or when the caller sets `RunConfiguration.TreatNoTestsAsError`.

A light run has the same time limit as any other. In Linux GitHub Actions, the bash wrapper checks the command and runs it directly on the runner, as it does for `--guards`. A checkout whose wrapper has no `--light` fails on the option; merge `main` into it.

### Mutation loops

**One run per slot, released between runs.** Do not put the wrapper around the loop: that holds one slot for every mutant. Leave the loop outside and call the wrapper for each mutant's test command, so that other agents' runs get in between:

```bash
for mutant in mutants/*.patch; do
    git apply "$mutant"
    tools/test-slot.sh --light -- tools/pr-shepherd.tests.sh   # for .NET, use the normal dotnet test wrapper
    echo "$mutant: exit $?"   # non-zero: the mutant was caught
    git apply -R "$mutant"
done
```

Run the loop itself in your tool's background mode. A loop over `dotnet test` builds each mutant first (`dotnet build <project>`, outside the slot). If the loop script was itself started with `--light`, its `dotnet test` calls still take a normal slot each.

### Waiting

A waiting run says on stderr who holds the slots of the class it wants: each run's start time, age, process id and a short command description. It omits paths and free-form arguments so the lines can be pasted into an issue. It prints at once, after every five minutes of waiting, and when a holder goes over its limit.

### The time limit

A run may hold its slot for **30 minutes**; `--guards` may hold its one slot for **60 minutes** for the whole sweep (#5795). The clock starts when the slot is taken, so waiting does not count. `-Timeout <n>[s|m|h]` sets another limit for one call (a bare number is minutes; at most 24 h): `tools/test-slot.sh -Timeout 2h -- dotnet test ...`. A run over its limit is stopped with every process it started, the slot is freed, and the wrapper exits **124** with a line naming the limit and the command. Give a long opt-in run (the deck soak) its own `-Timeout`.

`dotnet test` through the wrapper also gets `--blame-hang` with a third of the limit (10 minutes by default, 20 under `--guards`) and a mini dump, unless you pass your own `--blame-hang` options. When no test finishes for that long, the run fails and the project's `TestResults/` folder (git-ignored) keeps a `Sequence_*.xml` that names the tests that were running and the dump of where they stopped. A dump can be large: delete it when you are done.

A waiting run's message marks any slot held longer than its limit (`[held 97 min, over ...]`). A wrapper from a checkout without the limit enforces none, so it can show there: merge `main` into that checkout.

### Wait and run times

The wrapper keeps a local record, so that slow test commands can be split into time spent waiting for a slot and time spent running. A call that takes a slot, or is stopped while it waits for one, adds one line of JSON: the UTC time it started to wait, `waitMs`, `runMs` (`null` if it never got a slot; it covers the whole command, with any build and test discovery, not the build `--guards` does before it queues), `category`, `filter` (whether a test filter was given) and `exit`. The category is one of a fixed list: a test project's name without `Majik.` (`Core.Tests`, `Core.Api.Tests`, `Bot.Tests`, `Bot.Tests.Integration`, `Server.Tests`), `solution`, `other-tests`, `guards`, `light` or `other`. A line holds no path, argument or name. A newly measured filter adds `count` to its record. A filter refused for its size records `"status":"refused"`, its `count` and a null `runMs`. Other calls refused before queueing, nested calls that do not take a slot, wrappers killed from outside, and the Linux runner generally leave no line.

The record is in a per-user local folder (`majik\test-slot-times` under the local application data folder; `MAJIK_TEST_SLOT_LOG_DIR` names another): `times.jsonl` and one older `times.1.jsonl`, at most 2 MiB each. Writing it never changes a run's output or exit code; a locked, full or missing folder costs the line and at most a few seconds. A checkout whose wrapper predates the record adds nothing to it.

The private `method-counts` subfolder holds the per-suite tables shared across worktrees. A missing, damaged or unreadable table leaves the filter's count unknown.

```bash
pwsh -NoProfile -File tools/test-slot-times.ps1                                    # everything kept
pwsh -NoProfile -File tools/test-slot-times.ps1 -From 2026-12-21 -To 2026-12-21    # a range of UTC days, inclusive
```

For each category it prints the number of runs, how many never got a slot, were filtered, failed or hit the time limit, and the total, median and 90th percentile of wait and run seconds. Focused commands show up as `focused-build` and `focused-test`. The `all tests` line and the share of time spent waiting leave light runs and both build categories out because they use separate slots.

## Test rules

xUnit + FluentAssertions + Moq. Tests mirror source folder layout under `Majik.Core.Tests/`. Arrange with `TestGame` (`Majik.TestSupport/`, a real game built by `GameBuilder`): do not construct players or services in a new test. Its `README.md` lists the API and how to rewrite an old arrange step; the folders not migrated yet still use `Majik.Core.Tests/Helpers/`. Rules-engine tests live under `Majik.Core.Tests/Rules/`.

A contained engine fault (`EngineDiagnostics.Report`, the facade's own included) is read with `using var faults = EngineDiagnostics.Collect();`, opened before the game starts: it holds the faults of the calling flow's games only (#5023). The process-wide `EngineDiagnostics.Reported`, `GameFacade.OnEngineDiagnostic` and `GameFacade.OnEventHandlerError` are the host's, and the build fails on them in a test project; for event-handler exceptions set your own game's `facade.EventBus.OnHandlerError`. A subscriber that throws, an assertion in it included, fails the test on whose flow it ran: `TestGame` and `TestBus` watch their own buses, and the API and bot test projects set `TestBus.Report` as the facade's sink ([README](../../Majik.TestSupport/README.md)).

No test depends on the wall clock (#5136). Wait for the task or signal itself, move a `FakeTimeProvider` where the code takes a `TimeProvider`, and use `Benchmark.Within` for performance assertions that run with `MAJIK_BENCHMARKS=1`. Turns, prompts and search iterations bound the work. Use `HangGuard.Bound` (five minutes) or `HangGuard.BoundMilliseconds` (for xUnit attributes) to end a hang. `HangGuard.Hung(...)` reports what the test waited for and the state of the thread pool.

`WallClockInTestsGuardTests` counts sleeps, delays, short waits, clock comparisons in loops, stopwatch use, scheduled cancellation on the real clock and short xUnit timeouts (#5141, #5190). An unreadable cancellation length counts as short. Zero, infinite and proved cancellation lengths of at least one minute are exempt, as are lengths driven by a test clock. For a helper parameter the guard follows direct callers and checks the shortest positive length. For a loop it follows clock comparisons through methods, local functions and properties up to three calls deep. The older sites are in `wall-clock-test-sites.tsv`, which only shrinks.

**Data the tests share** (the pool built as cards, a line family's lines) is built by whichever test touches it first, and that test must not be charged with the contained faults the build reports (#6414): build it with `OutsideAnyTest.Run` (`Majik.TestSupport`). Suppressing the flow around `Task.Run` does not do this, since a caller that blocks on the task may run it itself, so the build fails on `ExecutionContext.SuppressFlow` in a test project. `Majik.Core.Api.Tests` does not pre-enumerate theories (`xunit.runner.json`): no data source has run before the first test, a filtered run starts in seconds, and `--filter` selects a theory by its method, not by one row's arguments. A theory there is also one test case to `--blame-hang`: its first row's result ends it for the collector, so the rows after it count as inactivity (420 s in the CI Api and guard legs), and a run killed that way says `All tests finished running` and names no test. A theory with more than 1,000 rows is therefore a `[SlicedTheory]` (#6458): 64 test cases that run one after another, with the class, method and row names of a plain theory, and its data still read only when it runs. `TheoryRowsStayBoundedGuardTests` fails a larger plain theory and a slice of more than 600 rows.

A static field that can change is shared by every game in the process, parallel tests' included: keep state on the game or its objects, and declare a lookup table with a read-only type. `ProcessWideStateInventoryTests` (`Majik.Core.Api.Tests`) lists what exists and only shrinks (#5136). A test bounds a bot search by iterations, never by milliseconds or the shared search gate (`BotDecidesByWorkNotTimeGuardTests`).

A script suite (`tools/status-page/*.test.mjs` and the others) leaves the checkout clean: CI's `script-suites` legs fail on any file a suite leaves. A stand-in for a command accepts only the calls it knows and fails on any other, and a recorded call is recognised by its command and whole arguments, never by text anywhere in the line (a random folder name ending in `gh` is not a call of `gh`).

<a id="seat-wrappers"></a>
A test that wraps a seat (to watch, record or spoil its answers) makes the proxy with `SeatProxies.Over<TProxy>(inner)` (`Majik.TestSupport`), never `DispatchProxy.Create<IPlayerAgent, ...>`, and a class that holds an agent declares `IEntryDecisionAgent` and forwards it: a wrapper that drops a role of its seat makes the wrapped bot answer by another route than the client's (`SeatWrapperGuardTests`, `SeatRoleInventoryTests`). The full-game gate records a `[bot-no-policy]` warning as a `BotNoPolicy|...` signature.

<a id="record-examples"></a>
**Record examples (#6085).** The equality of every record of a definition is proved from its example: a class deriving `RecordCase<T>` in its own file under `Majik.Core.Tests/Definitions/Cases/`, named `<Outer><Type>Case` (`EffectDef.Draw` is `EffectDefDrawCase`). `DefinitionCases` finds the classes by reflection, once per process, among all types of the test assembly (public or not, nested or not), so a pull request that adds a record adds a file and edits no list. `Make()` returns a new equal value on each call and its type is the record the case is for (a record a test cannot name, a private frame, is made through its base: `RecordCase<FrameDef>`). Optional: `Different()` (values that must not equal it), `Refused()` (constructions that must throw `ArgumentException`), `OneInstance` (a singleton or a class compared by reference; say why in a comment). `DefinitionCaseRegistryTests` fails a concrete `IDefinitionData` type of the engine with no case (naming the file to add), a case that makes another type than its `T`, a case with no parameterless constructor or an open generic one, and two cases for one record (naming both classes). `Cases/EarlierRecordCases.cs` holds the cases of the records that came before the registry; add new ones in their own files. The shape of the move is the `definition-record-cases` rewrite in `scripts/codemod/`.

<a id="frame-cases"></a>
**Frame cases (#6085, PR B).** Add a `FrameCase<T>` to `Cases/Frames/<DeclaringFile>Cases.cs`. Frames declared in the same production file share one case file. A case makes an example and declares `Built`, `OnACopy` and `Replacements`. The replacement count defaults to zero and is checked exactly. `BuiltAbility.Of<TAbility>(read, value)` checks the exact ability type and its value. Each `CopySighting(reading, values)` describes what a reading should find on the copy. Shared readings live in `Cases/CopyReadings.cs`.

Use `Shown<T>.Of(parts)` for an observable part and `Nothing("why")` when the frame contributes none. Use `NoGeneratedCardYetFrameCase<T>` only if the generated definition registry has no card using the frame. Both sweeps fail when they meet that marker. The build guard checks hidden faces for the marker too. The handwritten factory and printed-text routes can already use some of these frames. Their build and copy coverage is tracked in [#6187](https://github.com/Majik-Gaming/majik/issues/6187).

The build sweep compares the full ability list in order, with intrinsic land mana abilities last (CR 305.6). The copy sweep reads the values named by the card's frame cases in printed order on a token, a renamed token and a permanent that becomes a copy (CR 707.2). Both sweeps require each applicable case to be reached. The independence guard checks case source and calls through test helpers. Keep runtime building and binding in the sweeps.

<a id="departure-cases"></a>
**Departure cases (#6085, PR C).** Put each new declaration in its own file under `Majik.Core.Tests/Definitions/Cases/`. A `DepartureCase.Named` supplies the whole face's expected trigger counts for graveyard, sacrifice and exile, in that order. Supply a graveyard timing only for a watcher that functions there. Use `NamedDeparture.NotBuilt` for an unproved printed departure trigger with no built watcher. The guard fails when that watcher appears so the entry can be replaced with a firing expectation.

A `DepartureCase.LineRule` contributes the firings of each matching printed line. Match the line independently of the engine family reader and runtime. The resolver adds contributions in printed order. Duplicate names, two rules on one line, and mixing a named case and a rule on one face fail with the origins. The factory inventory is independent of the cases. A firing or printed self-departure with no declaration fails the sweep. `Cases/EarlierDepartures.cs` holds the migrated names.

### Allocation checks

Use `AllocationMeasurement.MeasureBytes(...).AtMost(limit)` for fixed allocation budgets, including zero. Move setup into
`beforeEachPass` so its allocations are outside the sample. Use `MinimumWarmBytes` when a
collection during warm-up invalidates the sample, as with weak caches. Use `MeasurePairedBytes`
when a change has a baseline to be sampled in the same pass: a pair that never runs without a
collection is measured one side at a time, so assert it with `ForGrowthBaseline` and `AtMost`.

A growth check cannot see a constant cost for each object. Keep the comparison with the baseline
of the change, or a bound for each object, beside it, and give the larger input at least four
times the smaller when the growth is of the cost for each object.

The sampler prefers clean passes. A collection can add work by clearing warmed caches.
If no pass is clean, a disturbed
pass can prove the bound by fitting within it. For a growth check, use `ForGrowthBaseline()`
for the smaller input and `AtMost` for the larger input. The baseline prefers a clean pass.
It can use the smallest disturbed sample when five disturbed samples are within 2% of it.
Agreement establishes repeatability and can include a consistently rebuilt weak cache.
Use a clean window when the assertion needs to exclude that rebuild. Sampling is capped at
128 attempts with at least five attempts to establish agreement. When the initial two-second
budget expires with no clean pass, a batch whose smallest disturbed pass allocated under
1 MiB may keep looking for a clean pass for up to 60 seconds total. This cutoff counts in-pass
warm-up and both sides of a paired measurement. Warm-up bytes still stay out of the assertion.
The guard lists the remaining direct calls to `MinimumBytes` for comparison baselines and
measurement self-tests.

Tests that still count bytes directly are listed in
`Majik.Core.Tests/TestSupport/legacy-allocation-counters.tsv`. Remove the row after its last
direct counter call is migrated.
Use `ObserveProcessBytesAsync` when a diagnostic spans asynchronous work and needs a
process-wide count.

For repeatability evidence on GitHub, add `--allocation-stress` to a narrow
`tools/test-remote.sh -- dotnet test <project> --filter "…"` selection. It builds once and runs
the selection 20 times. A second thread allocates and collects during the first sample
window of each measurement.
The pressure result lists the longest representative batch times. Each time is the shortest
observed attempt for that invocation, measured without its fixture setup or the collection
worker's join.

## A file for each slice

Slices that append to one shared list or edit one shared reader put each other in conflict on every merge. Add yours in
a file of its own (project item 355260242):

A card slice does not delete its cards' rows from `whole-card-not-played.tsv`
([why](proofs.md#whole-cards-from-their-lines)): the scheduled cleanup does.

| You add | Your file | Found by |
| --- | --- | --- |
| A new effect's words in the whole-card games of a triggered line | `Majik.Core.Api.Tests/Families/TriggeredEffects/<Name>EffectGame.cs`, a `TriggeredEffectGame` that reads the words and checks what they did (copy `SampleEffectGame`, and give `Example` a printed line: a test fails when the games read it some other way). Do not add a property, a regex and a clause to `TriggeredWords`; widening a wording it already reads is still an edit there | reflection; two that read the same words are refused |
| A new definition record's second-effect reads ([project item 358013513](https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=358013513)) | `Majik.Core.Api.Tests/Families/SecondEffects/Reads/<Record>Reads.cs`, a `SecondEffectRead<TRecord>` for the concrete engine type. Do not add a case to the `switch` in `SecondEffectReads.cs`: it takes edits to its existing cases only | reflection once per test process |
| A second-effect game (the key it delivers) | `Majik.Core.Api.Tests/Families/SecondEffects/Games/<Name>SecondEffects.cs`, an `ISecondEffectGames` naming the key, the cited operation, the helpers and the test row; tag the test `[SecondEffectCase]`. Every declared key is required. Take the key from the `second-effect-gaps` artifact of the catalog leg | reflection |
| An instruction or an event of the triggered product | `Majik.Core.Api.Tests/Families/TriggeredRows/<Name>Game.cs`, with `Excludes` for the pairs it cannot play ([how](casting-and-abilities.md)). What it remembers about a game goes in a `PerGame<T>`: the one fixture plays more than 100,000 games, and a dictionary keeps them all in memory. Do not add a clause to `TriggerProductInAGameTests` | reflection |
| An effect that casts a spell while it resolves | `[CastsWhileResolving]` on its type. `CastPermissionGuardTests` has no list to edit | source scan |
| Replaced hand-written cards | `Majik.Core.Api.Tests/Definitions/replaced-factory-cards/<first card>.txt`, written by `replace-factories --apply`. Do not append to `replaced-factory-cards.txt` | every file of the folder |
| A record example, a frame case | [your own file](#test-rules) | reflection |
| A covering-tests row | `tools/covering-tests/<your branch>.tsv` | every file of the folder |

A second-effect reader returns `ReadFlow.Children` to walk the record's children or `ReadFlow.Stop` after handling the node.
A file replaces whatever the `switch` would do for its record, its family's case included, so an `ObjectFilter` leaf returns
`read.AddCharacteristics(node)`, a `CostSpellFilter` calls `read.AddChosenFace()` first (and adds nothing more when it
returns true), a `CostDef` calls `read.EnterCost()` first and a `ConditionDef` appends `/condition` to `read.Role`.
Two files for one record fail discovery, a record may not be both in a file and named in the `switch`, and a record that
is gone fails the build or discovery.

The lists of `PartialTemplateBinds` have no checked-in counts: remove a spell's line and nothing else. An entry is a verbatim string (`@"Name"`) on its own line.

## Bot games over the card pool

`Majik.Bot.Tests/BotPlay/` generates legal singleton decks from the playable cards only (the engine's admission check) from a cycle seed, so that every playable card is in at least one deck: Commander decks played at four seats, and 60-card decks played at two, which also hold the cards Commander bans. Each deck plays 8 games with the client's bot (`BotSeat.Create`). No shared deck list is used. A test that deals games on every pull request ends them at `BotPlayRunner.ShortGameTurns`: each released card deals other decks, and a board that doubles at every upkeep doesn't reach the format's last turn in time.

A run is red for no game played, fewer than half of the dealt cards cast or played, a playable card in no deck (also one the deck check refuses at every seat count), a game not started within the time limit (`cycle incomplete`), or a failure class that `bot-play-known.tsv` does not list: the full-game gate's signatures, and any invariant violation that `invariant-allow-list.tsv` does not list. A class names no card, deck or seat, so one defect is one finding. Where a tracked fault needs a circumstance (a bot that does not pay with sacrifice mana), the invariant records it and it is part of the class, so the known row hides nothing else. A case file is written for the three shortest games of a class and for the shortest game of each card seen in it; it holds the decks, so it replays after the pool changes (at the commit it was written at). A known row not seen is reported, not failed.

The runner stops a game when its battlefield exceeds 2,000 permanents. The report lists each such game as `Grown|<most common permanent name>` with the turn, event and battlefield size. Growth fails the run when it stops more than 1% of played games. One game is enough when its board held less than a tenth of the limit as that turn began (`Growth|WithinOneTurn`): a board that doubles takes turns, a loop that makes permanents does not. A game that times out below the limit still produces a `Timeout` finding.

A cycle then plays up to two more rounds (`MAJIK_BOTPLAY_ROUNDS`, 3): new decks from the cards not yet cast or played, with other companions. The report ends with what each card did and three lists of the cards the bot never cast or played: never drawn, drawn but never offered, and offered but never taken (offered: a cast or land play; an ability on offer does not count), grouped by card type and reason, and the activated abilities offered and never used. `coverage.json` beside it holds the counts per card: games, reached hand, offered, weighed by the bot's own rules, cast or land played, each activated ability, entry choices. `CoverageRecorder` records them without changing play (`CoverageRecorderTests`: the same seed gives the same game with and without it).

`.github/workflows/bot-play.yml` runs one cycle every night (seed: the year and day of the year, so each night deals other decks) and by dispatch, never on a pull request. File one item for each new class and add its row. The watcher says each red night ([red scheduled runs](ci-and-merging.md#red-scheduled-runs)), because a later night can find a new class while an older one is open. Each run keeps its report and cases as the `bot-play` artifact for 90 days: `tools/bot-play.sh replay <run id> <n>`.

## Suites outside the deck and proof tables
- `Majik.Core.Api.Tests/IndependentReprove/`: probes that replay the decks' lines through wire commands only.
- `Majik.Bot.Tests/FullGameGate/`: bot-vs-bot full-game gate over every archetype pair (no fault, zone desync or no-change action; known failures allow-listed by signature) and the opt-in deck soak (`MAJIK_DECK_SOAK=1`, `Category=DeckSoak`).

The full-game gate's state reader accepts a Project 4 draft identity made up of its item node, draft node and numeric row ID. An explicit legacy-issue mapping uses the draft's current Status. A verified Done draft counts as closed. An unrecognized or unreadable draft uses the gate's existing unknown-state policy, and mapped issues never fall back to their old issue state.
