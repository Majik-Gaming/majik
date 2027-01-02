# Banned members, generated tables and counts that only fall

The build-time bans, the tables a generator writes, and the counts that only fall. The rules an agent must follow are in `CLAUDE.md`; this file is the detail. Edit this file, not `CLAUDE.md`, when a change alters what it says.

## Banned members (raw mutators, printed reads, hand-built games, capturing card lambdas)

The build with analyzers (CI, or `tools/full-check.sh`; a local build skips them) fails on a new raw state mutation (counters, damage, life, tap) or printed-characteristic read (`HasType`, `BasePower`, `is Creature`) in `Majik.Core` / `Majik.Core.Api`; on one player taken from several there (`players.First(p => p != me)`: use `ContextOpponents`, three to five players are legal); on a player, game service, driver or priority loop constructed outside `GameBuilder` there, in `Majik.Bot` or in a test project; on a card zone set by hand in a test; and on a new non-`static` lambda that card behaviour keeps (`Majik.Core/CardData/`). The error names what to use. Leave unused `BannedApiBaseline.tsv` allowances for the scheduled maintenance PR. See `Majik.Core.Analyzers/README.md`.

## Generated tables and counts that only fall

Built so that two pull requests do not meet on a line (#4869); `scripts/generated-tables.tsv` lists every table with its switch and tests, and each guard's failure names the command.

- A count that only falls has **no checked-in number**: the guard compares it with the same count on `main`, read through git (`Majik.TestSupport/Ratchet.cs`; `Ratchet.Rises(name, tree => counts)`). The banned-API totals, the layer matrix's expected failures, the unproved three-seat rows and `UnimplementedCards.CastWays` work this way. Do not add a `const int Ceiling` or a totals file: every pull request that lowers it would conflict with every other.
- The base is the merge base of `HEAD` and `origin/main` locally, and `MAJIK_RATCHET_BASE=HEAD^1` in CI (what the change is merged onto, in the merge queue too; the checkouts fetch two commits for it).
- An intended rise is a new row in `Majik.TestSupport/ratchet-growth.tsv` (`ratchet, key, from, to, why`; the failure message prints it). A row inherited from the comparison base has already been used. The maintenance PR deletes merged rows.
- A pull request can lower a measured count while leaving its allowance alone. The daily `lower-ratchets.yml` workflow runs `bash tools/lower-ratchets.sh` on main and opens a signed-off maintenance PR when files change. The merge queue has no bypass. The workflow uses `PR_REFRESH_TOKEN` (which also needs Pull requests read and write for this) to push a maintenance branch and open a PR that triggers CI and DCO. A reviewer can queue it through the usual checks. Until that PR merges, the committed allowances still apply: a later change can bring a count back up to its allowance, never above it. Running the job on every push would not close that gap, which lasts until the maintenance PR merges.
- The registry uses `count`, `total` and `ratchet` for scheduled allowances. `pr-refresh` merges their rows when needed and skips their writers. Exact proof outputs and inventories used by the engine still track the implementation in the same PR.
- The tables (one row per file, card or line) merge row by row with the driver `majik-rows`: run `python scripts/merge-rows.py --install` once per clone, or `python scripts/merge-rows.py --resolve` after a merge stopped on conflicts. In a count table the lower count wins. When both sides changed the same row, regenerate the table from the merged tree. GitHub runs no merge driver, so after each push to `main` the workflow `merge-rows.yml` (`tools/pr-refresh.sh --rows-only`, #4897) merges `main` into open pull requests that conflict only in these files and pushes; `git pull` before pushing again. What it leaves (any other conflict, or the same row changed twice) is `tools/pr-refresh.sh <PR>`'s.
- A new table goes into `scripts/generated-tables.tsv`, with its end state (below), and `.gitattributes`.
- After regenerating, `tools/pr-refresh.sh` runs `merge-rows.py --worse` with each table's `judge` column: a rewritten row that is worse than the merge of both sides stops the refresh as a regression. A table with no row columns is not judged. An inventory that lists only the unusual cards uses the `N~values` form: a listed row that turns into one of the values is worse, and so is a new row with one of them for a card that was already playable (its done record was complete on `main` or at the merge base, so it had the usual verdict). A new row for any other card is not: it may just have become playable. Not stopped: a new row for a card only the branch plays, or for one with rules but no complete record; the pull request's diff shows it, and the inventory's guard still fails the verdicts it forbids. A judge that crashes is reported as a crash, with its error, not as a regression.
- A snapshot whose records are not one row each is a folder with one file for each record (`Majik.TestSupport/FolderSnapshot.cs`), never one file with all of them (#4898): the OpenAPI document and the JSON card parity golden work this way. It goes into `scripts/generated-tables.tsv` with the judge `files`, not into `.gitattributes`.


The unresolved mana-line inventory (CR 605.1a) keys each entry by canonical card, face, printed line number and full text. Its guard compares declared modes on the deck-built card and keeps unread cost, output and rider shapes in the table until proved. The generator checks that keys are a subset of the base inventory before it writes. The introducing change uses a pinned snapshot. Later changes require the base table and remove stale rows.

## Release inventories

A generated definition selects the covering-test rows of its own path and of the C# path
it had before the format switch (older rows name that one), and the pack manifest guard. Per-card checks read its canonical name and faces
from the data. A data-only edit refreshes stale test outputs with normal
incremental builds so the checks read the latest pack. A data file anywhere
else than `CardData/Defined/Generated/<ClassName>.def.json` is in no build, so
the selector refuses it.

After generating a cohort's definitions and records, run `tools/release-cohort.sh [<base>]` before `tools/full-check.sh`.
It compares the working tree with its merge base with `origin/main` (or `<base>`) and builds and runs the declared
inventory tests and the per-card checks over the changed cards ([testing](testing.md)).
Editing an inventory writer's test source runs that writer over its full inventory,
even when the diff names no cards. The command prints the proposed table diffs and fails on new
exceptions or missing cases. A table with a new exception keeps its previous contents while you
investigate the named card and verdict; if the row is right, write the table with its writer (the
command names the switch). A writer that dies part way leaves its project's tables as they were.
A scheduled allowance (`ratchet`, `count` or `total` in the registry) is checked and never written: a
rise fails, and a stale row waits for `lower-ratchets.yml`.

Mark a writer method with `[Trait("ReleaseCohort", "MAJIK_UPDATE_…")]`, using `ReleaseCohortFiltered` when
it can replace only the cohort's rows. Use `"check"` for a decision guard. `tools/release-cohort.sh --check`
checks the declarations against the generated-table registry.

## End states (#5372)

A ratchet or a generated table is a cost every pull request pays, so each one says when it ends. The last
column of `scripts/generated-tables.tsv` holds the end state, in a fixed vocabulary that
`GeneratedTablesTests.EveryRegisteredTable_NamesWhatEndsIt` checks:

| Value | Meaning |
| --- | --- |
| `permanent` | A view or a proof that always exists (the catalog, the done records, the places a ban allows). |
| `zero by #N[,#M]` | A count that ends empty when those items are done. Then an analyzer ban replaces the scan, and the guard and the table are deleted. |
| `deleted with #N[,#M]` | It describes code that item deletes (the factories, the JSON definitions, a legacy contract). |
| `undecided` | No item owns it yet. Listed for the architect; not guessed. A new table may not be `undecided` (`GeneratedTablesTests.ANewTable_CannotBeUndecided`): name the item that ends yours. |

`enters`, `handchoice` and `maytriggers` list only the cards whose verdict is not the usual one
(`ExceptionInventory`): the guard measures every card, and a card that behaves as expected changes no file. `sweepers`
lists every card: each row also records which permanents the card changed on each side.

Changing a value is an edit of that one column and the "Why" cell below. A table whose end comes is deleted with
its row, its `.gitattributes` line, its switch and its guard in one pull request.

### The registered tables (2026-12-09)

Rows are the lines of the file or files, without comments (a header row counts).

| Table | Generator switch | Guard | Files, lines | Registered | End state | Why |
| --- | --- | --- | --- | --- | --- | --- |
| `banned` | `scripts/banned-api-baseline.py` | (the check tests of its generator) | 8, 10,470 | yes | `undecided` | Mixed, so no one item. The `non-static card lambda` rows end with #4631 (its acceptance deletes the capturing-lambda baseline); `IPlayerAgent` rows with #4615 (step 8.6); the test projects' `SetZone`, `new Player` and `new EventBus` rows with the factory-test migrations (#4517, #4518) and #4669; the printed-read rows (`HasType`, class tests) stop at the "classified floor" of structural step 5, which is not zero. |
| `records` | `MAJIK_UPDATE_CARD_RECORDS` | CardRecordGuardTests | 3148, 15,491 | yes | `permanent` | The proof ledger: one file for each card, whose claims never go away. |
| `overloads` | `MAJIK_UPDATE_UNCALLED_OVERLOADS` | UncalledOverloadGuardTests | 2, 1,234 | yes | `deleted with #4631` | #4631's acceptance: the legacy-overload baselines are empty and deleted; the factories they list go with it. |
| `seats` | `MAJIK_UPDATE_THREE_SEAT_TABLE` | ThreeSeatTableTests | 1, 339 | yes | `permanent` | The proof ledger of every printed line that names opponents (line-shape design 7.2). Its unproved rows only fall (`unproved-three-seat-lines.tsv`). |
| `zones` | `MAJIK_UPDATE_ZONE_FUNNEL_SITES` | ZoneFunnelScanTests | 1, 534 | yes | `undecided` | 497 of 534 rows are in factories, binders or spell templates (they go with #4631); 37 are engine code (costs, keywords, `Fx.cs`, `CardDefRuntime`) that no item owns. |
| `damage` | `MAJIK_UPDATE_DAMAGE_FUNNEL_SITES` | DamageFunnelScanTests | 1, 5 | yes | `deleted with #4631` | All 5 rows are in factories or a spell template: they go with #4631. |
| `targets` | `MAJIK_UPDATE_TARGET_POOL_SITES` | TargetSpecInFactoriesGuardTests | 1, 328 | yes | `undecided` | 320 of 328 rows are in factories, binders or spell templates (#4631); 8 are `CardDefRuntime`, `TargetFilters`, `EffectDefinition` and a few engine classes, which it does not delete. |
| `onebyone` | `MAJIK_UPDATE_ONE_BY_ONE_MOVE_SITES` | SimultaneousMoveGuardTests | 1, 88 | yes | `undecided` | 74 of 88 rows are in factories, binders or spell templates (#4631); 14 are engine code (costs, `Game.Leaving`, `RingState`, `CardDefRuntime`) that no item owns. |
| `wallclock` | `MAJIK_UPDATE_WALL_CLOCK_SITES` | WallClockInTestsGuardTests | 1, 44 | yes | `undecided` | 44 test sites, each a test to rewrite; no item. |
| `abilityyou` | `MAJIK_UPDATE_ABILITY_YOU_SITES` | GrantedAbilityPlayerCaptureGuardTests | 1, 527 | yes | `zero by #5274` | All 527 rows are factories, binders or a template that read "you" at build time: that is #5274, whose title names this baseline. |
| `mana-lines` | `MAJIK_UPDATE_MANA_LINE_INVENTORY` | ManaAbilityCostsGuardTests | 1 file | yes | `permanent` | The deck-built mana lines awaiting binding or semantic proof. |
| `costs` | `MAJIK_UPDATE_COST_INVENTORY` | CostModifierInventoryTests | 1, 645 | yes | `undecided` | An inventory of cards whose text changes a cost, with a shrink-only `KnownUnregistered` list; nothing says when it is replaced by the catalog. |
| `refusals` | `MAJIK_UPDATE_SWEEP_REFUSALS` | TemplateRefusalGuardTests | 1, 18 | yes | `deleted with #4631` | Lists the spell templates that refuse a text; the templates go with #4631. |
| `coverage` | `MAJIK_UPDATE_DECK_COVERAGE` | BuiltInDeckCoverageTests | 2, 1,437 | yes | `undecided` | The built-in decks' cards in real games; the done records now carry the proof per card. Nothing says when it goes. |
| `wholecardlist` | `MAJIK_UPDATE_WHOLE_CARD_LIST` | WholeCardListGuardTests | 1, 1 file | yes | `permanent` | The playable cards the whole-card kit does not play whole. Only falls against `main`: the writer takes rows away and adds none, so a newly playable card must be played. A scheduled allowance (`ratchet`): a row the kit now plays waits for `lower-ratchets.yml` and [allows nothing meanwhile](proofs.md#whole-cards-from-their-lines). |
| `mutants` | `MAJIK_UPDATE_MUTANT_COUNTS` | FamilyMutantCountTests | 1, 1 file | yes | `permanent` | The floor of the mutants the mutation audit plays for each family (#5564), one row each. A count may rise and never fall: the audit is one case for each family, and a case that played fewer mutants would pass. The rows are a floor, not a copy: a rise or a new family fails nothing, so no other pull request can fail this table in the merge queue. |
| `validation` | `MAJIK_UPDATE_DECK_VALIDATION` | DeckValidationTableTests | 5, 717 | yes | `undecided` | Per-deck tables of printed lines proved by `[Validates]` tests; the line-shape design keeps `[Validates]` but nothing says when the deck tables go. |
| `enters` | `MAJIK_UPDATE_ENTERS_INVENTORY` | EntersTriggerLookBackInventoryTests | 1, 195 | yes | `undecided` | A measurement of the whole class that lists only the cards whose verdict is not the usual one, with a shrink-only list whose entries each cite their own item; no list-level item. |
| `handchoice` | `MAJIK_UPDATE_HAND_CHOICE_INVENTORY` | HandChoiceInventoryTests | 1, 1 | yes | `undecided` | Same as `enters`. |
| `sweepers` | `MAJIK_UPDATE_SWEEPER_INVENTORY` | SweeperInventoryInAGameTests | 1, 18 | yes | `undecided` | Same as `enters`. |
| `maytriggers` | `MAJIK_UPDATE_TRIGGERED_MAY_INVENTORY` | TriggeredMayInventoryTests | 1, 58 | yes | `undecided` | Same as `enters`. |
| `parity` | `MAJIK_REGEN_JSON_PARITY` | JsonCardDefToCardDefParityTests | 1428, 70,168 | yes | `deleted with #4631` | The golden digest of the JSON card definitions, which #4631 deletes (run-time JSON loading, 1,378 files). |
| `openapi` | `MAJIK_REGEN_OPENAPI` | OpenApiContractDriftTests | 2, 24 | yes | `deleted with #3565` | The legacy server contract: it goes if #3565 decides the server goes. |
| `funnels` | `kept by hand` | (the check tests of its generator) | 8, 200 | yes | `permanent` | The places a banned member may be used (the one way through): exists while the bans do. |
| `sourcezones` | `kept by hand` | EntersEffectSourceGuardTests | 1, 108 | yes | `deleted with #4631` | All rows are factories: they go with #4631. |
| `notcastable` | `kept by hand` | PartialTemplateBindsTests | 1, 1,317 | yes | `undecided` | 1,317 spells with no spell definition; they leave as node slices prove them (#5384, #5383), but nothing says every one does. |
| `growth` | `kept by hand` | (the check tests of its generator) | 1, 30 | yes | `permanent` | Empty whenever no ratchet has an intended rise; it exists as long as the ratchets do. |
| `layershadow` | `kept by hand` | LayerShadowTests | 1, 3 | yes | `zero by #4479,#5019` | Its 3 rows cite #4479 and #5019; the table is empty when both are fixed. |
| `catalog` | `MAJIK_UPDATE_CATALOG` | CatalogFactGuardTests, CatalogCalculationTests | one standing file per family; optional scenario file per partition; `pins.tsv` one value per line | yes | `permanent` | What each whole-line family says about itself (standing, cells, exclusions, blocks) under `Majik.Core/CardData/Catalog/Facts/`, and the pins of what the catalog reads from the printed pool (`pins.tsv`, #6063). The seven aggregate reports are generated on read. |
| `definitions` | `MAJIK_UPDATE_DEFINITIONS` (`generate-definitions --existing`) | GeneratedDefinitionGuardTests | 105, 1386 | yes | `permanent` | The generated card definitions (#5893): one `.def.json` file for each card. A conflict or a drift is regenerated; see [card data](card-data.md#generated-definitions). |
| `rulesmap` | `old` | — | 0 | no | `deleted with #6148` | The retired tracked path. `tools/rules-map.sh` builds the map on demand and CI reports changed rules. |
| `rulesmap-owners` | `kept by hand` | RulesMapGuardTests | 1, 102 | yes | `permanent` | The hand-kept map from rules to the board item that owns the gap. |
| `exceptions` | `kept by hand` (`nochange-allow-list.tsv`: `MAJIK_UPDATE_NOCHANGE_ALLOWLIST`) | ExceptionListTests and each list's own class | 12, 355 | yes | `permanent` | Exception lists kept as data files (#5828, below). The files stay while their guards do; the entries only fall. |

### Catalog facts (#5973)

Each whole-line family has a standing file, `family-<name>.tsv`, with its status, scenario counts,
exclusions and what blocks it. It is projected from the family registry's own cells and real-game check, not from the
catalog build, so it cannot see a card record, a row, a node or another family. Two pull requests that prove different
families edit different files and cannot make each other's facts stale (the drift of #6549 with #6550, #6560).

A family with two or more partitions (`triggered`, `spell-instruction` and others) uses `family-<name>.tsv` for the
standing and blocks only (`cells` and `exclusions` say `per partition`) and one scenario file per partition. The
scenario files record the real games and exclusions for each cell. The file name encodes the partition ID as
lowercase UTF-8 hex after `partition-<name>--`, so IDs containing characters such as `+` remain distinct.
The catalog checks that those cells add up to the family totals. So two pull requests that add partitions to one
family edit no file of each other's, and a count cannot merge cleanly to a wrong number. A family gets its partition
files when it gets its second partition. The files name every game, so a game added or renamed for an already proved
cell changes its partition's file too: run the writer, and expect a conflict when two pull requests change the same
partition's file in neighbouring lines. A branch from before a family was split conflicts in the family's file;
`tools/pr-refresh.sh` takes `main`'s side and regenerates.
Rows, nodes and owner keys are not tracked: the reports are built from the checkout, so they are calculated from the
current pool, records and proofs when they are made. A folder still holding a `row-*`, `node-*` or `owner-*` file
reports each as an `orphan`, and the writer deletes it.

What the facts no longer show as a diff: a reader that stops reading a line of a card that is not proved. It shows in
the reports (`rows.tsv`, `families.tsv`). A card whose proof or citation changes is still a diff in its record, and a
family that loses a cell, gains an exclusion or changes form is still a diff in its file and fails
`TheCatalog_IsCurrent`.

`CatalogFactGuardTests` compares the expected path set and contents in PR and merge-queue CI. To update changed facts
and prune obsolete ones, build the updated records and run `tools/catalog.sh --update-facts`. Run `tools/catalog.sh`
to read the reports under `artifacts/catalog/`.

The reports are not tracked, so `CatalogCalculationTests` guards the calculation in the same CI jobs. It works out the
figures that follow from records, readers and proofs a second time, and compares what is read from the printed pool with
`Majik.Core/CardData/Catalog/pins.tsv` (#6063): a digest and a count of the rows, a digest and a count of the node readings,
and each coverage measure that counts the printed pool only, one value per line, no card text. Proving a card changes none
of them.

The pins change only with a pool refresh or a change to how a printed line is cut. Examples include a new keyword in
`OracleLines` or changes to `LineText`, `RowNormaliser`, `NodeSplitter`, the type-line classification used by
`AbilityCatalog.KindOf`, or the embedded pool loader. The file is generated by the same writer as the facts, so
`tools/pr-refresh.sh --regenerate <PR>` rewrites it after a merge of `main` (a conflict in it takes `main`'s side and rebuilds
it), and by hand `tools/catalog.sh --update-facts` writes it with the facts. The test fails on a stale file and names that
command.

A changed pin is meant, so it is made visible twice: it is a small diff in the pull request (one line per value, so the
digest and the count that moved are the lines to read), and `CatalogCalculationTests.ThePins_ChangeOnlyWithAFileThatCutsAPrintedLineOrHoldsThePool`
fails when the file differs from the revision the change is merged onto while none of the files that cut a printed line or hold
the pool does (the list is in the test: add a path there when a new file takes part in the cut). CI checks against `HEAD^1`
and fails if that revision is unavailable. The pull request that changes the pins says what changed in the cut, from
`tools/catalog.sh` on both revisions (its template asks for it).

### Exception lists as data files (#5828)

A list of exceptions that card pull requests edit is a data file, not a C# dictionary: one entry per line,
tab separated, sorted ordinally by its key columns, `#` comments at the top only. `Majik.TestSupport/ExceptionList.cs`
reads it and refuses an unsorted file or a key listed twice, `ExceptionListTests` checks every registered one, and
`scripts/merge-rows.py` merges it by row, so `tools/pr-refresh.sh` (and `merge-rows.yml` after each push to `main`)
resolves two branches that edit different entries with no agent. A new one is a registry row named `exceptions`
(switch `-`, key columns, judge `count` when its last column is a count that only falls, the guard class that reads
it) and a `.gitattributes` line.

The merge is three-way, not a union of the two files: an entry one side removed stays removed, so a fixed card
does not come back. The same entry changed on both sides (or removed on one and changed on the other) is left to an
agent; in a `count` list, where only the counts differ, the lower count wins. A list is still exact where its
guard is: a stale entry fails it.

| List (was) | Guard |
| --- | --- |
| `DeckCardBehaviour/broken-behaviour.tsv` (`DeckCardServiceBehaviourTests.Broken`) | a listed card that works fails |
| `DeckValidation/characteristics-not-yet.tsv` (`CharacteristicsInAGameTests.NotYet`) | `EveryNotYetCard_StillFails`, which replaces the skipped test each entry had |
| `deck-cards-not-implemented.tsv` (`UnimplementedCardsTests`) | a listed card that is playable fails |
| `DeckValidation/unproved-lines.tsv` (`UnprovedLines.cs`) | a listed line that is proved fails |
| `DoneRecords/HandBuiltLines.txt` | `UnbuiltLineGuardTests`: a line that is no longer built in code, or that a family now proves, fails until its row is removed; a row `main` does not have fails too |
| `DeckCardBehaviour/up-to-targets-gaps.tsv` (`UpToTargetsGuardTests.KnownGaps`) | `UpToTargetsGuardTests` |
| `Multiplayer/unproved-three-seat-lines.tsv` (`UnprovedThreeSeatLines.cs`) | a listed line that is proved fails |
| `Effects/effects-on-animated-creatures.tsv`, `Targeting/animated-permanent-targeting.tsv`, `CardData/build-time-service-captures.tsv` | the site counts are exact |
| `CardData/SpellTemplates/one-player-walks.tsv` (`SweepSelectorGuardTests.Allowed`) | a walk that is gone fails |
| `Majik.Bot.Tests` `invariant-allow-list.tsv`, `nochange-allow-list.tsv` | the full-game gate names or fails stale entries |

**Survey (2026-12-14).** Hand-edited lists in the test projects that more than one card pull request a week edits and
that stay in C#, with the reason:

| List | Why it stays |
| --- | --- |
| `BannedApiBaselineTests` | No list of its own: the counts are in the generated, row-merged `BannedApiBaseline.tsv`; its rows are test data. |
| `CharacteristicsInAGameTests.CoverageCannotSeeTheEffect` | No entry has left it since 2026-12-01, so it is under the threshold; it moves to a data file if that changes. |
| The `NotYet` dictionaries of the line families (`Families/`) | One small dictionary for each family, each with fewer than two removals in the surveyed week, so two pull requests rarely meet in one. |
| `DeckCardServiceBehaviourTests.Checks`, `UpToTargetsGuardTests.AtLeastOne` | Test code and a rule citation, not exceptions. |
| `UnimplementedCardsTests.Refused` / `PlainWords` | One sample card for each source of refusal, with expected text built from engine lists; a swap chooses a new sample, which a merge cannot. |
| `SideTablesFollowTheCopyTests`, `ResolutionPaymentReachGuardTests`, `TargetSpecGuardTests`, `SacrificeChoiceEffectGuardTests`, `EntersWithCountersGuardTests`, `LifePaymentGateGuardTests`, `DiscardChoiceGuardTests`, `ReplacementRegistrationInventoryTests`, `PrintedCostsGuardTests`, `AuraEnchantGuardTests`, `ProcessWideStateInventoryTests` | Two to four removals each in the week measured, from lists keyed by engine type or mechanism where two open pull requests rarely drop neighbouring lines. Move one here when it collides. |
| `OnePipRuleGuardTests`, `ResolutionPaymentClassGuardTests`, `CardDrawScanTests`, `TriggerTargetLegalityGuardTests` | Counts of engine sites keyed by engine file, with what the site is for. Edited often (4 to 12 commits in the week measured), mostly by mechanism pull requests, not card pull requests. Move one here when it collides. |
| `ObjectStateClassificationTests`, `CostModifierInventoryTests`, `CreatedEffectsTrackTheirObjectsGuardTests` | Lists keyed by engine type, state field or cost mechanism, edited with the engine change that adds or moves one. Move one here when it collides. |

### Not in the registry

The registry lists tables a generator writes and files a row merge keeps. These are not in it, and have no row:

- **The ban lists** (`Majik.Core.Analyzers/BannedSymbols.txt`, `CountedBans.*.txt`, `PlayerPickGuard.txt`) say
  what is banned; the counts that fall are in the `banned` rows above. They are `permanent`, except
  `CountedBans.Decisions.txt`, which is `deleted with #4615` (step 8.6 deletes `IPlayerAgent` and the list).
- **The per-card factory snapshots** (`Majik.Core.Tests/Snapshots/card-data/` and `Majik.Core.Tests/Snapshots/snapshots/`, 200 files each,
  rewritten with `SNAPSHOT_RECORD=1`, which the registry's switch check does not look for because it is not
  `MAJIK_UPDATE_*`): `deleted with #4631`, since they snapshot what factories build.
- **The runtime JSON card definitions** (`Majik.Core/CardData/Cards/`, 1,428 files): data, not a baseline;
  `deleted with #4631`. Their golden digest is the `parity` row.
- **Hand-kept shrink-only lists inside guard classes** (about 57; below). Each is a static list or
  dictionary in the class that guards it, with a reason and, mostly, an item for each entry; the count of
  entries is checked by the class itself, or by `Ratchet` against `main`. They are not tables (no generator, no
  row format, no switch, no merge key), so the registry's columns do not describe them, and a row for each would
  be 57 lines of `undecided`. Their end state is "empty when the items their entries cite are done";
  no item owns the list as a whole. Listed here so that nobody has to find them again; whether they get a
  registry kind of their own is the architect's decision.
- `Majik.Bot.Tests/FullGameGate`: GateBotIsTheClientBotTests
- `Majik.Core.Api.Tests/DeckCardBehaviour`: AutoPaySacrificeSourcesInAGameTests, CantBePreventedInventoryTests, EntersWithCountersGuardTests, ManaSpendRestrictionsInAGameTests, StartingPositionGuardTests, TextOnlyTargetRestrictionGuardTests, UpToTargetsGuardTests
- `Majik.Core.Api.Tests/DeckValidation`: UnprovenKeywordsGuardTests
- `Majik.Core.Api.Tests`: LandRouteClassTests, MissingCastWaysAreRefusedTests, PhyrexianManaInAGameTests, PickForAnotherPlayerGuardTests, PlayerReplacementWiringGuardTests, ProcessWideStateInventoryTests, ResolutionPaymentReachGuardTests, UnimplementedCardsTests, UnsupportedSpellsTests
- `Majik.Core.Api.Tests/LayerMatrix`: LayerMatrixCeilingTests
- `Majik.Core.Tests/Analyzers`: BannedApiBaselineTests
- `Majik.Core.Tests/CardData`: AdditionalCostBindingGuardTests, AttackTriggerGuardTests, AuraEnchantGuardTests, BuildTimeStaticEffectsGuardTests, ChooseCardNameGuardTests, ChooseCreatureTypeGuardTests, EntersAsCopyPoolGuardTests, GraveyardExileInventoryTests, LoyaltyTargetsGuardTests, ManaAbilityCostsGuardTests, OptionalTriggerGuardTests, PrintedCostsGuardTests, PrintedKeywordsGuardTests, ReflexiveTriggerInventoryTests, ReplacementRegistrationInventoryTests, SacrificeChoiceCostGuardTests, SacrificeChoiceEffectGuardTests, SpellDefinitionPrecedenceTests, StepTriggerYouGuardTests
- `Majik.Core.Tests/CardData/SpellTemplates`: CounterUnlessBindingClassTests, EdictClassTests, TemplateTargetFilterScannerTests
- `Majik.Core.Tests/Costs`: CardCostChoiceInventoryGuardTests, ManaEffectCardsGuardTests, PayXLifeAdditionalCostClassTests, PrintedAlternativeCostTests, XCostClassTests
- `Majik.Core.Tests/Layers`: LayerEngineContractTests
- `Majik.Core.Tests/Players/Agents`: CreatureSacrificeActivationPolicyGuardTests
- `Majik.Core.Tests/Primitives`: DiscardChoiceGuardTests
- `Majik.Core.Tests/Rules`: LegendRuleGuardTests, LifePaymentGateGuardTests, ProtectionQualityGuardTests
- `Majik.Core.Tests/Services`: ApnapOrderGuardTests
- `Majik.Core.Tests/Simulation`: SideTablesFollowTheCopyTests
- `Majik.Core.Tests/Stack`: StackObjectsHoldNoBareObjectGuardTests
- `Majik.Core.Tests/Targeting`: TargetSpecGuardTests
- The engine's own lists in production code (`Majik.Core/CardData/UnimplementedCards.cs`, `UnsupportedSpells.cs`,
  `PrintedAdditionalCost.UnchargedAdditionalCosts`, `Mana/PrintedSpendRestriction.cs`) are of the same kind.
- `Majik.TestSupport/ratchet-growth.tsv` is registered (`growth`); counts with no file at all
  (`Ratchet.Rises(name, ...)` in `ProcessWideStateInventoryTests`, `LayerMatrixCeilingTests`, `MissingCastWaysAreRefusedTests`) are compared with `main` and have no table.

The missing-face table records the full seed name, layout and Oracle ID of each printing with a face missing from the player build. The guard compares identities with the merge base. The scheduled ratchet job drops repaired printings. A removed seed row needs a verified import alias before it can leave the pool. The empty table remains a guard after the last layout migrates.
