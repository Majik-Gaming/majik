# Proof of cards: deck validation, done records, catalog, three seats

What proves a printed line and a card, and the generated tables that record it. The rules an agent must follow are in `CLAUDE.md`; this file is the detail. Edit this file, not `CLAUDE.md`, when a change alters what it says.

- `Majik.Core.Api.Tests/DeckValidation/`: per-deck tables (`*-validation.tsv`) of printed lines, proved by `[Validates("Card", line)]` real-game tests; unproved lines are listed in `unproved-lines.tsv` (read by `UnprovedLines.cs`) with an open issue each. See its `README.md`.
- **Done records** (`Majik.Core/CardData/Records/`, #4886; owner decision #4884): a card is refused (`CardImplementation.NotProved`, summary "Not yet proved in a game") until its record proves every printed line in a real game. That is every card of the pool, with a definition or built from its text alone (#4937): teaching a binder or a spell template more text releases no card by itself. One generated file for each card with a definition and for each other card a test claims a line of: each printed line (line 0 is the characteristics), the `[Validates("Card", line)]` tests that claim it, and a hash of the printed card, so errata take the proof away. To prove a card: write the real-game tests in `Majik.Core.Api.Tests` with `[Validates]` on each (the card need be in no deck), run `MAJIK_UPDATE_CARD_RECORDS=1` with filter `CardRecordGuardTests`, build again and commit the card's file. `CardRecordGuardTests` fails on a playable card of the pool without a complete record, a card with a definition and no record file, a record that differs from the tests and the card data, and a named test that plays no game. The test projects build games that play unproved cards (`ProvingGames`, a module initializer in each); a test of the refusal asks for a player's game (`new TestGame(playersGame: true)`, or `GameOptions.UnprovedCardsArePlayable = false`). The pool's `IsImplemented` flag reads the records like the deck check (`DeckCheck`, `CardPlayability`) and `BotDeckAvailability`; the sweeps read `HasRules`, so they still cover unproved cards ([card data](card-data.md)). The refusal is one of `CardImplementation.RefusalOf`'s, with its summary for a player. `GameOptions.UnprovedCardsArePlayable` is internal: no client, server or bot host can set it. `BotDeckCatalog.Archetypes` is the decks a player can be offered, the ones a game plays in full; `BotDeckCatalog.AllArchetypes` is every list, for the bot's models, the full-game gate and the audits. A `[Validates]` test that is skipped or wrapped in `ExpectedFailure` proves no line.
- **Ability catalog** (#5343, step L1 of the line-shape proof design). `rows.tsv` lists the normalized printed lines and their families, status and owners. `families.tsv` describes the families and `nodes.tsv` lists the readings produced by the catalog's existing line splitter. `summary.tsv` shows the pool, proof and coverage totals. Run `tools/catalog.sh` to generate all nine reports under `artifacts/catalog/`. The status page publishes them together with their source revision. Daily history goes to the `metrics` branch.

  **`needs.tsv`** has one row per refused card. `held` and `holds` mark an exception entry, line 0 characteristics, or an open line without a proof unit. `needs definition` marks cards that require a definition. `open lines` counts printed lines that still need work. `row ids` and `line node ids` group IDs by printed line number (`1=id,id|2=id`). Join them to `rows.tsv` and `nodes.tsv`. `node ids` is the distinct union of the missing readings. A playable card with a family reading for that node supplies a witness. `wiring lines` identifies additional lines the engine leaves out even though their readings are known to families. `per-card proof` identifies cards whose open row units are covered by other cards' tests. The last column identifies cards that need composition or proof and have no other listed work.

  **`parts.tsv`** gives each part's `rank`, `node id`, cards it `finishes` after the preceding parts, cumulative cards `finished`, and cards it could finish `alone`. `reading` gives its normalized text and `example` gives the printed line that uses it on the most cards. The first 2,000 positions favor the reading that finishes the most cards, then the sum of 1/remaining over the cards it advances, then ordinal ID. A pair goes first when its finish count per part exceeds the best single pick. After 2,000 positions the remaining parts follow their original `alone` counts and ID. Each included card counts once at its last part. Cards with holds, missing definitions, additional engine wiring or no missing reading get no finish credit. These figures are ceilings that assume the new readings work in each card's context and receive the necessary proofs.

  **`next.tsv`** gives each existing work unit its earliest `part rank` through the matching open rows, or the node ID itself. Aliases can share a rank. Use `parts.tsv` for finish counts across the order. Units without a part rank follow by kind, including the definition unit and groups for holds, wiring, per-card proof, and remaining work with no open reading. A card with a missing reading is in no per-card proof group: `parts.tsv` counts it. `unlocks` retains the original standalone calculation (#5889) for each row or node route. `completes` counts cards whose rows not done are all in the unit, regardless of playability. `share` sums the fraction of those open rows handled by the unit. `pairs.tsv` retains pairs of rows, families and `definition` that only together unlock three or more cards.

  For keyword nodes (#5888), `nodes.tsv` shows `reader exists` when whole-line readers cover every occurrence and `family proved` once those readers have family proofs. `next.tsv` skips a keyword node when every occurrence is read, when its rows all belong to whole-line families, or when one identical open candidate row covers it. An unwitnessed reading can still appear in `parts.tsv` and rank its row or family. `tools/catalog.sh` prints the D0 gate from node and row coverage on three or more cards. CI checks the tracked family facts under `Majik.Core/CardData/Catalog/Facts/` and the semantic catalog guards.

- `Majik.Core.Tests/Multiplayer/`: the three-seat table `three-seat-proofs.tsv` (#4812), one row per wording (`OpponentWording`: each opponent, target opponent, each player, an opponent, defending player) of every printed line of an implemented card that names opponents, proved by `[ThreeSeatProof]` / `[ThreeSeatCase]` real-game tests at three seats. A new card whose text names opponents makes the table stale: regenerate it with `MAJIK_UPDATE_THREE_SEAT_TABLE=1` (filter `ThreeSeatTableTests`) and add its proof. An unproved "each opponent", "target opponent", "each player" or "an opponent" line is listed in `unproved-three-seat-lines.tsv` (read by `UnprovedThreeSeatLines`) with an open issue; the unproved "defending player" rows only fall, counted against main (no number is checked in).

- **Unresolved mana lines** (#4074, CR 605.1a): the deck-built mana inventory supplies a specific reason for an unresolved activated mana line. A player's game checks it before the done record, after other specific refusals. Proving games can exercise other lines of the card. An inconclusive structural comparison can coexist with a proved line. A current done record for that exact line supplies the proof. The deck check also uses inventory reasons for cards the pool flags as unimplemented. Inventory discovery uses the deck build and the printed lines independently of playability.
- **Three-seat refusal** (#4817, owner decision #4885): the three-seat table is `Majik.Core/CardData/three-seat-proofs.tsv`; it lives with the engine, which reads the embedded copy, so build again after regenerating it. A game that began with three or more seats (CR 800.1) refuses a card with an unproved row (`ThreeSeatProofs`, `CardImplementation.NotProvedAtItsTable`, summary "Not yet proved with three or more players."); a game of two seats does not ask, and the test projects' proving games play it. It is one of `CardImplementation.RefusalOf`'s refusals, so the snapshot, `CardPlayability` and the deck check agree. Ask the deck check and the bot decks for the table the deck will sit at (`DeckCheck.Problems(..., seats)`, `CardPlayability.RefusedIn(..., seats)`, `BotDeckAvailability.Of(archetype, cards, seats)`, `BotCommanderDeck.Problems(cards, seats)`); without a number they answer for two seats.

`ThreeSeatTableTests` checks every multiplayer wording on a card with a complete, current record. `tools/release-cohort.sh` runs the check when a release changes cards, including when a line already has a tracking issue in `unproved-three-seat-lines.tsv`.

An opponent-cast trigger checks the caster against the source's current controller, including team membership (CR 102.2–4, 109.5). The instant-or-sorcery Spider partition proves both spell types, the fixed token's ability to block a flyer, and an independent cast from each opponent at a three-seat table.

The records stay in the engine's card-data tree. Builds embed them and the three proof lists in
`Majik.DefinitionPack.dll`. Rebuild the project you run after editing these files so it receives the new assembly.

### Constructed activation verification (#6312)

The required catalog guard builds the union of cards with complete embedded or freshly derived records into a player's library. It joins each printed activation with a whole-line family definition to one retained activation on the same card and face, in its printed section. It checks the installed effect, ordered costs, timing, zone and targets. An identical line needs a separate installation. The guard also counts the activated lines whose proof has no typed operation to compare, and fails on such a proof that its list does not name, so a family cannot leave the comparison unseen. Mana and loyalty abilities, spell, static and replacement lines and extra activations are outside it (#6069, #6319 to #6321). For supported JSON activations, the interpreter records the exact effect it materialized in the verification flow. The independent game proofs still run, and deck eligibility continues to read the existing records.

#### Named games as evidence (#6317)

An activated line that only `[Validates]` games prove has no typed operation to compare, so the same guard plays those games again on fresh builds (`DoneRecords/ActivationReplay.cs`). The harnesses `TestGame`, `LiveTable` and the factory-spells table hand each game to `ProofCases.Attach`, which does nothing outside a replay. The construction audit records the card's own abilities when the game builds it by name. The replay matches the activation event to that registration and follows that exact stack object through resolution. A hand-built namesake or a stack copy cannot supply evidence. The face, activation zone and ordinal identify the site across fresh builds. When another explicit activation on the face is still unchecked, the registration must also identify the printed paragraph. A passing game must fail an assertion in the test body when that site alone resolves to nothing. Setup and teardown failures never count. Replay stops checking a line once all eligible sites have witnesses, since further games cannot change the set of candidates. A skipped or unrunnable game, one no harness shows, one that crashes without the effect and one that still passes are no evidence, and a line left with two abilities it cannot tell apart fails. The fix is a sharper game: assert the outcome so its loss fails an assertion (not a `Single()` or a cast that throws), and give each activation of a card a game that uses it alone. Spell, mana, loyalty and static lines are not replayed (#6319 to #6321).

#### Triggers, keyword instances and equip (#6318)

The same guard runs `DoneRecords/ConstructedTriggers.cs` on each complete card. Each printed occurrence uses up its own installation on its face and section (CR 113.2c).

- **The live binding** (`DoneRecords/LiveBinding.cs`): the ability its typed input builds over the same bearer is compared with the installed one: source, the player it was built for, active zones (storm's is the stack), and everything the condition, targets, effects and intervening "if" captured. A condition of the right class on another step, player or card differs.
- **A family's triggered frame** is compared that way with the installed `FrameProgram` (the whole record and no extra behaviour), or with the text binder's `TextProgram` of the same event and effect text, asking "may" exactly where the text does. Any other trigger line with such a text program is compared the same way.
- **A trigger with no typed program** (a factory's closure) is found by replay: a cited game, or a case of the family's per-card theory that names the card, must fail an assertion with that trigger alone resolving to nothing. A line that names several events ("enters or dies", "and whenever") needs that evidence **for each event**: the replay silences only the firings for one event at a time (`DoneRecords/LineEvents.cs`), whether one registration watches them all or there is one for each. Separate trigger sentences also need distinct evidence (CR 603.11). Quoted abilities belong to the object receiving them. When an entry effect attaches the source to a creature it puts onto the battlefield and sets up that creature's sacrifice on departure, the sacrifice is delayed (CR 603.7a). The cited game covers it without requiring a separate registration on the original card. A condition inside a factory's closure is not compared, so its games must include the near misses (CR 603.4, #6444).
- **Keywords**: a marker for each printed occurrence, with the card as source, its owner as controller and the printed number; prowess, exalted, melee, bushido, soulshift, storm, undying, living weapon and evoke also need their `KeywordProgram` trigger, bound as the keyword and value build it, so two printed prowess need two of each; changeling is checked by the card's creature types; "Equip [cost]" by `EquipActivatedAbility` with that mana cost, the class's own target and no restriction or cost provider of the card's. A generated cycling frame also needs its own hand activation with the printed price, the tagged self-discard and its resolution: one draw for plain cycling, or a search with the printed quality for typecycling.
- **Two installations of one line** fail ("installed twice").
- A keyword or line a later item compares is counted as not compared, by name and item. A keyword in no list fails.

The constructed comparison uses `Majik.Core.Api.Tests/Fixtures/guard-expectations.tsv`. Add an independent
`constructed.trigger | Cascade | true` row for a triggered keyword outside `KeywordTriggers` or a
`constructed.activation | Crew | true` row for a battlefield activation whose registration must stay with its keyword.
The `constructed.later` group records the deferred comparison and its issue, as in
`constructed.later | Flashback | null | #6320`. Use tabs between fields.

  Counted-size games use `counted.size | Gatebreaker Ram | [2,2] | no Gate`. Work out the power and
  toughness from the card's printed line and the shared board. The fourth column can explain the
  calculation. Pump membership uses `pump.claim.enters | Affa Guard Hound | 1`, with the number of
  claims by that card in the partition. The spell partitions check only the cards that have a row. A
  reading uses the `pump.read.spell-team` group, the key `["Charge",1]` and the value
  `"Creatures you control get +1/+1 until end of turn."` on one line. Keep each row beside its
  neighbours. For a branch that still edits the old lists, preserve its diff and transfer each changed
  expectation to the corresponding row. For an old reading count change, identify the added or removed
  printed lines and check their card, line number and text.

For keyword enforcement in player snapshots, an existing mechanism takes one row in
`Majik.Core/Abilities/keyword-enforcement.tsv` and a real-game `[ProvesKeywordMechanism]` test.
For example, `Flying | combat | 70` uses tabs between keyword, mechanism and rank. Rows are stored by keyword
and presented by rank within the mechanism, with ordinal keyword order for ties. Names supplied by
`KeywordTriggers` begin the trigger mechanism's row automatically. The production inventory is embedded in
the engine assembly.

A game that cannot tell two of a card's triggers apart is too weak: give each line a game that asserts only its own outcome.

The creature-cast pump partition proves a mandatory trigger for any creature spell its controller casts. Its fixed power and toughness bonus and trample share one target and expire in cleanup (CR 603.3d, 608.2b, 514.2). A color requirement on a separate cost reduction belongs to the spell cost and has its own proof (CR 601.2f).

#### Definitions and installed abilities (#6319)

`DoneRecords/ConstructedDefinitionComparison.cs` runs last (`Order` 50) and reads each proved line that no other comparison claimed, from its citation as `ConstructedTriggers.Read` does (the family's `DefineReading`). A line whose family defines nothing is counted as not compared, by kind, proof and item.

1. **Declared.** A card built from a definition holds each ability record of the line by value (`SourceParagraph` ignored), one for each printed occurrence on its face and section gate (CR 113.2c); or its face holds the line's spell (CR 113.3a). A spell on another route is compared by `ConstructedLines.SpellDifference`, and a difference there is counted for #6320.
2. **Installed**, on every route. The engine builds what the line should have made, through `DefinitionBuild.MaterializeFace` over the same live card, with a host that keeps what it is handed and installs nothing (the seam `CopiedFace` uses). So a new frame needs no list here. Each recorded ability is matched to one unused ability of the card on that face and gate, each recorded replacement to one the card's build registered (`FaceReplacement` on the face, CR 614.12), each battlefield registration to one of the card's. `LiveBinding.Same` opens mana abilities, activated abilities, costs, the static marker, replacement effects and mana reads, field by field, ignoring identity and timestamp. A keyword marker matches by keyword and number. The check fails if the build changed the card, its replacements or its registrations.
3. **Nothing left over.** When every mana line of the card matched, a mana ability of the card that no line used fails (CR 605.1a), or "{T}: Add {R}." would match a card that makes any colour. The mana a basic land type gives (CR 305.6) is no printed line.

A card built with no abilities fails on its line, named. Two lines that are equal need two installations. The 7 lines of `enchant-creature` (the frame installs nothing) keep the declared check alone; a `could-produce-mana` line is compared installed like the rest, with the lands and the colour-or-type it reads.

Not compared yet, and counted: cycling on an old route and mana from a factory that differs from the frame only in its "can tap" check or damage payer (step 2 of #6319), and the lines a named factory builds as an effect registered at build time (#6321).

#### Adding a constructed-line comparison (#6506)

Add one class in its own file under `Majik.Core.Api.Tests/DoneRecords/` implementing `IConstructedLineComparison`. Give it a public parameterless constructor. `ConstructedLineGuardTests` discovers it and passes the printed row, its records, and the built card and seat during the existing library visit. Use `build.Claim(line.Number)` for each line the comparison checks, including lines it submits for replay. Report diagnostics and counts through `ConstructedLineReport`. The guard requires each comparison to claim at least one line and gives each printed occurrence one owner. A comparison can check several parts of its own line.

The comparisons run by ascending `Order`, with ties sorted by fully qualified type name using ordinal comparison. The existing activation, tapped-entry, trigger and definition comparisons run in that order (0, 10, 20, 50), followed by the default order for new comparisons. A comparison that cannot compare a line yet calls `build.NotCompared(line, kind)`: only a line still unclaimed when the build is done is counted. Use `build.Consumed` to share the installed abilities each comparison uses up. For a line that an existing comparison already owns, extend that comparison or move the whole line's check together.

### Every word of a playable card is built

`DoneRecords.UnbuiltLineGuardTests` builds every playable card as a game does and fails when:

- a printed activated, triggered, mana or keyword line has no ability, or a printed "only as a sorcery" or "only once each turn" is on none;
- a word of a card built from its text can be changed (for an unknown word, or for another the readers know: "two" for "three", "white" for "blue"), or a sentence, clause or narrowing word taken out, with nothing changing in the game. This includes each line a factory leaves to the text. Changing a word only for an unknown one is not enough: it unbinds the whole line, so a part that is matched and then ignored looks read;
- a line of a factory or hand-written definition that only a family's citation proves is neither compared with what the card installs, nor played for that card by its family's theory, nor shown by its shape in this guard. A new shape needs a check in `IsShownByShape`.

Fix the card or refuse it. Its lists hold words the engine takes into account another way, and factory lines with a phrase read from the text, each with the reason or the game that plays it; a part with no effect is never listed, and an entry no longer needed fails.

The guard compares fingerprints of two builds (`BuiltFingerprint`). Some objects are shared by every game of the process, so none of them may change once made: a value one keeps on first use would make the second build differ. `BuiltFingerprintTests` checks this for the pool. A mana cost, which keeps the plain costs it can be paid as, is noted by its symbols.

It does not see a flag that is set and enforced nowhere, or a part missing from a line built in code whose own `[Validates]` game does not assert that part: assert every part of the line in that game.

### Stock Commander admission audit

`Majik.Console commander-audit` checks the four stock Commander decks tracked in [the first-four milestone](https://github.com/Majik-Gaming/majik.project/issues/183). The audit and full-game gate share the stock manifests and the production `DeckCheck`. The fixture is a local JSON array of deck objects with `Name` and `List`. List entries use `Name`, `Count`, and `IsCommander`. Each property may appear only once per object. The manifests verify the cards, counts, and commander flags for all four decks.

The launcher rebuilds a clean checkout at the requested commit, verifies the checkout again, and publishes the reports after checking that it stayed clean and at that commit. The checks include untracked files regardless of how Git is configured to display them. Provide fixture and output paths outside the checkout.

```powershell
pwsh -File tools/commander-audit.ps1 -ExpectedRevision $revision -Fixture $fixture -Out $aggregate -DetailsOut $localDetails
```

For an existing build from that revision, the equivalent audit checks the loaded Console, Probes, Bot, API, and Core assembly revisions.

```powershell
dotnet run --project Majik.Console --no-build -- commander-audit --fixture $fixture --expect-revision $revision --out $aggregate
```

The aggregate has eight rows in deck and seat-count order, a manifest-set identifier, and problem and refusal counts. Format problems contribute to the admission verdict even when they have no card name. The optional detail report lists problem kinds and card names for local use. Exit code 0 means all eight rows passed, 1 means the completed audit found refusals, and 2 means the audit could not produce current evidence. The report records `gamesVerified: false` because completed games have their own evidence in the full-game gate.

Compare two audits by supplying both reports and the expected full commit SHA for each revision. The command checks the stock manifest and all eight deck and seat rows against their private diagnostics before emitting aggregate changes.

```powershell
dotnet run --project Majik.Console --no-build -- commander-audit-compare `
  --base-report $baseAggregate --base-details $baseDetails --expect-base-revision $baseRevision `
  --candidate-report $candidateAggregate --candidate-details $candidateDetails --expect-candidate-revision $candidateRevision `
  --out $comparison --expect-removals $expected
```

The optional local expectation is a JSON array of objects with `deck` and `cards` fields. List each affected deck once with the exact canonical names expected to leave its refusal set at both seat counts. An omitted deck expects no removals, and an empty array expects no removals from any deck. This mode requires zero new refusals and zero format problems in either audit. Use `--details-out` only for a local comparison with names. Exit code 0 means the comparison ran and the expectation, if supplied, matched. Exit code 1 publishes a comparison with an expectation mismatch. Exit code 2 leaves outputs untouched when an input fails validation or the comparison cannot be published. Two audit pairs with the same revision must agree on all findings.

For local stock game acceptance, run the Windows launcher with the same revision and fixture.

```powershell
pwsh -File tools/commander-acceptance.ps1 -ExpectedRevision $revision -Fixture $fixture -Out $report
```

The launcher builds one isolated snapshot of the requested revision and runs the admission audit on it first. An admitted run requires evidence from all nine stock cases and eighteen distinct games. Each case plays seeds 0 and 1 at its exact ordered table. A game counts only with complete standings, its expected starter, and a terminal winner or rules draw. Safety-net draws and a turn cap with players still in the game fail acceptance. The launcher publishes only the aggregate and its checksum. The fixture, TRX, and detailed test logs stay local.

Exit 0 means all eighteen games passed. Exit 1 means a completed admission or gameplay failure produced a current report. Exit 2 means the launcher could not verify or publish current evidence. Ordinary developer test runs can still omit the stock fixture.

##### A target deck's last card landed

Run the games at a revision of `main` that has the card, from a clean checkout of it (no untracked files). The fixture is the private 40-deck file `majik-selected-40-local-fixture.json` (below), the report a path outside the checkout, and the name the deck's published one. Pass several names as one comma-separated string.

```powershell
$revision = git rev-parse HEAD
pwsh -File tools/commander-acceptance.ps1 -ExpectedRevision $revision -Fixture $selectedFixture -Decks "Keen Engineering" -Out $report
node tools/status-page/refresh-commander.mjs --fixtures $fixtureFolder --acceptance $report
```

The launcher checks the fixture against the 40 public hashes in `tools/status-page/commander-manifests.json`. It adds up rows of one ordinal name and commander flag, then hashes UTF-8 tab-separated rows (name, total count, flag `0` or `1`, LF) in name and flag order; the games play that same list. It checks each participant at both table sizes before starting any game. Each named deck plays two seeds at two and at four seats against the finished stock decks, moving to a different seat for the second seed. Exactly four names also play together for both seeds. The report holds deck names, ordered seats, seeds and results, with no card name or path.

Exit 0 means every required game passed. Exit 1 means a refused deck (no game is played) or a failed game, and the report says which. Exit 2 means the launcher could not verify the run, for example an unknown name or a changed list. The refresh measures the reported revision and opens a draft pull request with the result. Once it is reviewed and merged, the page marks the deck finished while its admission checks stay clear.

#### The status page's Commander figures

CI cannot measure Commander admission because the deck lists are private.
`tools/status-page/refresh-commander.mjs` publishes per-deck counts. Keep deck lists and card membership private.
The card pool leads the page. **Completed** shows the first-parent changes of main over seven calendar
days. The build applies the catalog’s card-record judge to each side of every changed record. A new
edition rechecks the records against each edition’s own printed cards. Gains and losses must add up to
the change in the playable total. A change is dated by when its pull request merged, which GitHub is asked
for 100 commits at a time (the commit’s own time is when the merge queue made it, often 20 minutes before).
The page starts in UTC and uses the reader’s calendar with JavaScript; the list, the seven-day figure at the
head of the page and the graph of cards for each day count by the same days.

**Being built and checked** applies the same judge to the records of each open pull request and its
merge base. Only same-repository pull requests by authors with write access are included. Their Git
objects are read as data. Each change lists its own gains, and the section total counts each card once.
A request remains listed until it closes or its cards become playable on main. The timestamp shows when
the reading was made. **Checked, about to land** is a request in the merge queue, or a green one whose exact
head is approved as the watcher reads an approval ([approved heads](../../tools/README.md#approved-heads)).
A record file the judge cannot read in any open head leaves the whole section without a reading.

Start every new `.txt` or `.tsv` file in `Majik.Core.Api.Tests/Definitions/released-cards/` with
`# ` followed by one short sentence telling a player what the cards now do. The existing release readers
skip comment lines, and the status page uses that first one for both completed and open changes. The
release heading check enforces the first line on newly added files. The page keeps a few names visible
and the rest behind **Show all**.

**Finished decks** includes each deck with no refused card or other deck issue at both table sizes and
verified full games. The stock full-game result supplies proof for each of the first four individually.
Other runs have a named game revision in `verifiedDecks`. A later refusal voids the affected deck's proof.
The finished list orders decks by the UTC date of their game revision and then by name. The page omits a
date it cannot read and identifies decks that fall back.

**Progress over time** counts finished decks using the proof in each historical reading. When the
effective figures differ from the last publication, the graph labels the final point as the current page.
The missing-card series adds up cards left deck by deck. When the figures also hold `missingCards`, the
chart gives both the number of different missing cards and that sum.

**All 40 decks** lists decks by name. Search combines with the All, Unfinished and Finished filters,
with ten results per page. A deck waiting for game proof can show **Full games still to run**. Where the
seat counts differ the table gives both, along with other deck issues. One line gives the newest
measurement and its engine revision.

**Where the figures live.** The refresh publishes `commander-progress.json` and, when there are open
card changes, `card-work.json` together on `status-data`. The Commander file keeps the existing public
name union for older builders. New builders use that union when the companion file has yet to be
published. The checked-in copy holds reviewed full-game evidence and serves as the fallback for deck figures.

**The strict check** (`commander-data.mjs`) accepts the published shape, known fields and deck names,
sensible whole-number counts, real UTC dates and revisions on main. The detailed work reading must
agree with the union and the revision and time of its deck publication. The build checks its names
against the embedded pool before displaying them. The refresh counts `missingCards` once per canonical card across
the 40 decks, using the table size that refuses more of each deck (four seats on a tie). The page keeps
that count with the corresponding readings. If the newest file fails the checks, the page uses the last
valid one or the checked-in copy. A failed download of an existing file stops the build so it cannot
replace the current page with an older reading.

Put the two fixtures in one private folder outside every checkout: `majik-four-precons-full-lists.json` (the four stock lists above) and `majik-selected-40-local-fixture.json` (all 40 selected precons, from the local [MTGJSON lists](https://mtgjson.com/downloads/all-decks/), as objects with `name` and `list`). The measurement adds up rows of one card before the deck check, so a basic land listed once per printing is one entry. Name the folder with `--fixtures` or `MAJIK_COMMANDER_FIXTURES`.

```bash
node tools/status-page/refresh-commander.mjs --fixtures <folder> --after-merge                # what the shepherd starts
node tools/status-page/refresh-commander.mjs --fixtures <folder> --timed                      # the timed run
node tools/status-page/refresh-commander.mjs --fixtures <folder> --no-pr --out <file>         # measure only
node tools/status-page/refresh-commander.mjs --fixtures <folder> --force                      # measure now
```

**When it runs.** `tools/pr-shepherd.sh --loop` reads the head of `main` with its open pull requests (no extra call). When it moved, and the fixtures are in `MAJIK_COMMANDER_FIXTURES` (default `~/.majik/commander-fixtures`), it starts `--after-merge` detached and does not wait. The timed task is the fallback for a stopped shepherd.

The refresh measures new revisions of `main` and checks open card changes on the timed run even when the revision is the same. It builds `Majik.Console` once in its own worktree (`-m:2`, removed afterwards), runs `commander-audit`, `commander-acceptance-evidence` and `commander-measure.ps1` (`CommanderAdmission.Problems` at two and four seats for all 40), and refuses to publish when the revisions differ, the decks are not the 40 published ones, the figures disagree with the acceptance report, or the data branch already holds a newer revision. Changed deck counts or open card changes are published at once. The page shows the revision and time of the published measurement. One run works at a time, at below-normal priority: merges that arrive meanwhile are combined, and the newest revision is measured next. A dispatch that fails is tried again by the next run.

**Once the four priority decks are admitted** the full-game milestone needs the eighteen recorded games. Refreshes go on publishing the other 36. If the page still shows refusals in the priority group, they publish its zero counts with the outcome `AwaitingGames` (games still to be recorded); otherwise they leave that group as published, with its own revision and date. Until a result is published the run also prints the revision to play: run `tools/commander-acceptance.ps1` for it (above), then `refresh-commander.mjs --acceptance <report>`. A recorded result is still reviewed: that call opens a draft pull request to `main` (branch `chore/commander-progress-<sha>`), which a reviewer merges as usual, and does nothing while one is open. A published `Verified` or `GameplayFailed` result is not asked for again while the decks stay admitted. A report older than the published figures of the other 36 changes only the priority group.

**Running it on a timer (Windows, once per machine).** This one command registers it every 30 minutes, with no console window. Use the engine's main checkout, which `sync-main-checkouts` keeps current. Give both paths in full (the task starts in the system folder); put `\"` around one with a space. `/TR` takes at most 261 characters:

```powershell
schtasks /Create /TN "Majik Commander refresh" /SC MINUTE /MO 30 /TR "conhost.exe --headless node <engine checkout>\tools\status-page\refresh-commander.mjs --timed --fixtures <folder>"
```

The task runs as the person who created it, only while that person is signed in (a locked screen is fine). Runs missed while the PC is off or asleep are not repeated: the next one, within 30 minutes, does the work. It does not wait for a quiet PC or take a test slot: it starts no `testhost`, and builds with `-m:2` below normal priority.

The task needs `git`, `node`, `dotnet`, `pwsh` and a signed-in `gh` on the user's `PATH`. It logs to `refresh.log` in `~/.majik/commander-refresh` (or `MAJIK_COMMANDER_STATE`), which also holds its state, lock and build worktree.

**Reporting a failing refresh.** A `--timed` run, or a failed `--after-merge` run, keeps `health` in that folder: when a run last succeeded (nothing to do counts), whether it needs a person, and whether the last run failed. `tools/pr-shepherd.sh` reads it on each pass and writes one `COMMANDER-REFRESH` event when a run failed, when there has been no success for more than a day or a person is needed, and one `cleared` event afterwards. The loop says "no success" only after it has seen that for two hours without a gap of over half an hour, so a PC that wakes after a day is not reported before the timer has run. Nothing is sent to GitHub, and the event names no card or path; the reason is in `refresh.log`. Restart a shepherd that was already running (`tools/pr-shepherd.sh --restart`), and give it the same `MAJIK_COMMANDER_STATE` and fixtures as the task, if you set them. After removing the task, delete `health`.

### Whole-line family proofs (L10, #5380)

1. Define a public concrete `WholeLineFamily` with a public parameterless constructor. In its source file declare the rules, issue, and any partitions and exclusions. It reads and renders the full printed line. The reader defaults to `ProofForm.PerCardGames`.
2. Put `[PlaysFamily]`, `NotYet`, and any `Plays` or `Selects` predicates on the family's per-card game class. `FamilyRegistry.Claims()` supplies its citations to deck validation and done records. Keep those games in both proof forms and put new reader examples and near misses with that family's tests.
3. For the six-scenario form (L16), set `Info.Form` to `ProofForm.Scenarios` and add one matching `WholeLineProof<TFamily>` and the `[ProvesFamily]` games. The kit audits printed readings, partitions and mutations. See [enters-gain-life](../../Majik.Core.Api.Tests/Families/EntersGainLifeLinesInAGameTests.cs) for a registered family and [the worked fixture](../../Majik.Core.Api.Tests/Families/Fixtures/EntersGainLifeLineFixture.cs) for the kit. The fixture is audited and cannot claim pool cards. The keyword-action guard requires a real game for every applicable scenario, including Copy for explore, connive and exert.
4. To assign ownership, add `[CatalogOwner(typeof(MyFamily))]` on the game class. It uses that reader's public engine issue and owns `family:<name>`. Explicit keys replace the default. A row key wins over the longest matching `starts:<text>` prefix, then the family key. Historical assignments and independent prefix or `unit:definition` work can declare `[CatalogOwner(issue, keys...)]` in their own source files under `Catalog/Owners/`.
5. Regenerate records and rebuild. Run `tools/catalog.sh --update-facts` to refresh the tracked family and partition facts. Run `tools/catalog.sh` to read `families.tsv` and the assignments in `catalog-owners.tsv`. Put what a family reads and refuses, its rules and its partitions in its reader's doc comment (`Majik.Core/CardText/Families/`). Put what its games show and which cards stay unclaimed in the doc comment of its proof or game class. `TheReferenceDocumentsHaveNoFamilyEntries` reports entry headings, table rows and paragraphs throughout `docs/reference/`, including entries for families that have been renamed or removed. The generated `families.tsv` includes `rules`, `partitions`, `reader` (the type that cites under the name) and `games` (its `[PlaysFamily]` class). The catalog job's "Families" summary shows the family, status, cells, partitions, reader and games.

   A separately proved typed trigger partition owns its accepted frame shapes and its baseline and scenario games. The shared trigger reader and proof runner discover the respective implementations by partition ID. Rejected variants of a reserved shape cannot acquire a broader family proof.
6. A family that defines abilities also writes them: implement `IAbilitySourceWriter` next to `Define` and put its cases in its own `<Family>WriterTests.cs` ([each family writes its own abilities](card-data.md#family-definition-writers)). Do not edit `DefinitionSource`, `GenerateDefinitionsCommand` or the shared generator tests for a family.

7. The guards that audit a family run as cases of their own, so that none is the longest chain of the job (#5564). `FamilyProofGuardTests` has one case of `EveryReading_IsPlayed` and of `EveryWholeLineBaseline_FailsWhenItsLineIsRemoved` for each family the audit plays, and the mutation audit is cut into cases of about 300 mutants (`FamilyAudit.MutantsPerCase`), shared over the four `FamilyMutationLane` classes (a class is what xUnit runs side by side; a theory's cases run one after another). A family you register has its cases with no list to edit, and a failing case is named for its family. `Families/mutant-counts.tsv` is a floor of how many mutants each family plays: a count may rise and never fall, so a case that quietly plays fewer mutants fails. A rise, and a family with no row yet, fail nothing and need no edit of the table, so that two pull requests that each add mutants or families cannot fail one another in the merge queue; raise the floor on purpose, or give a new family its row, with `MAJIK_UPDATE_MUTANT_COUNTS=1` (or `tools/pr-refresh.sh --regenerate`). The shared guards play registered families' readings, mutants and removed lines once (#6573). Use the fixture audit methods only for a family or proof changed by the test. A scenario cell still plays its own representative game in every partition it declares.
8. A node family whose proof is a `TreeProof` declares its six cells once: `public sealed class MyCells : NodeFamilyCells<MyProof>;`, or `NodeFamilyCellsWithReplacement<MyProof>` when its `FamilyInfo` does not exclude the replacement scenario by rule. `FamilyRegistry.Cells` reads the family from the proof and one cell for each partition from `[ProvesScenario]`; override what a cell plays (`PlayCopy`, `PlayReplacement`, `Leaving`) where the family differs, and name the partitions with `[ProvesPartitions]` when other cells prove the rest.

For an example where a proved line belongs to a card that still fails the deck check, see the [landfall pump proof](../../Majik.Core.Api.Tests/Families/LandfallPumpProofTests.cs). The `front;P;T` reading covers only the creature face of a modal double-faced card (CR 712.6). The proof checks the other lines and the characteristics against the record, then checks the deck verdict at two and three seats.

Triggered-line games isolate sibling frames before the source enters or is copied (CR 603.2, 707.2). This lets a token-creation line be checked independently even when the new token would fire a second printed ability. An integration game plays both lines together to verify their interaction.

### Whole cards from their lines

`Majik.Core.Api.Tests/WholeCards/` plays every printed line of a card by asking the family that cites it for its game: a `[PlaysFamily]` class gives `public static IPlaysLine LineGame`. The kit names no card. It fails on a line whose family gives no game, on a line nothing proves, on a game that builds no such card, and on a contained engine fault its family's game does not expect. It plays every playable card all of whose family lines have a game; a line proved by a card's own test is that test's. Every other playable card with a printed line is on `whole-card-not-played.tsv`, one card a row, which only falls against `main`: a card that becomes playable is on no list, so it is played, and a line whose family has no `LineGame` fails with card, line and family named. Never add a card to the list; give the family a `LineGame` or leave the card refused. `WholeCardFailsTests` takes each family's abilities off a real card and requires the family's game to fail. Two lists only fall: the families with no `LineGame` (`whole-card-no-line-game.tsv`) and the test classes with their own theory rows for three or more cards whose lines families all read (`whole-card-per-card-tables.tsv`). So add no table or game for a card the kit can play: give the family a `LineGame`. A new class whose rows show something else about three or more such cards (an interaction, a refusal, a cost) says so with `[OwnCardRows("what they show")]`. A card on the list is not played whole by the kit: each family's own theory is still its proof. A row added to the list by hand fails too, and no row of `ratchet-growth.tsv` allows it.

**The list is a shrink-only allowance: a slice does not delete its rows** (project item 356290883). A row whose card the kit now plays is printed by `WholeCardListGuardTests` and fails nothing, so two card pull requests do not meet on neighbouring lines, and a card that two changes complete together passes in either order. The scheduled `lower-ratchets.yml` removes such rows. `tools/pr-refresh.sh` runs this guard on a merge of `main` and never writes the list. A row of a card that is **refused** or left the pool still fails and is removed in the same pull request: left behind, it would let the card come back without being played.

**A row left behind allows nothing**, however long it waits. A listed card that is not played must also be one that `main`'s own data shows `main` did not play: `main`'s record of it cites a family that `main` lists in `whole-card-no-line-game.tsv`, or `whole-card-declined.tsv` on `main` names it. Otherwise the guard fails with "main played it whole". Both lists are exact and only fall: `whole-card-declined.tsv` (family, card) holds the cards a family's `LineGame` does not play, so a game that learns a card takes its row out.

**The cleanup is waiting.** Until `Majik-Gaming/majik#6939` is merged, the token of `lower-ratchets.yml` is refused (403) and it opens no pull request. Rows the kit plays stay on the list meanwhile, which allows nothing (above).

What "played whole" shows: each family line of the real card, built with all its abilities, does what it says at a two-player table, one family after another. A card without the line fails. It does not show two lines working on each other, which needs an integration game, and it does not catch every wrong value: a generated definition is held to its printed reading by `GeneratedDefinitionGuardTests`, and the reading to the rules by the family's own proof. A `LineGame` must play everything the line says, so call every theory of the family that applies to the card (a "dies" line needs the game in which it dies), and check what changed, not only where an object is: a permanent that regenerated is on the battlefield just as one the spell never touched.

The unrestricted creature Aura game casts the card from a player's deck, checks that only creatures are offered,
and follows the attachment until its host leaves (CR 303.4a, 702.5a, 704.5m). Restricted enchant clauses have
games for their own legal targets. The whole-card game uses the other families for draws, departure triggers,
cycling, combat restrictions and other additional lines. The attached static bonus game compares the same
creature with and without its Aura after temporary effects expire (CR 514.2, 611.3b).

### Printed text is cut into lines in one place (L7, #5377)

A modal claim names the modes the test plays in one-based printed order. `[Validates("Card", line, 1, 3)]` claims modes 1 and 3. The done-record and deck-validation generators replay the tests and verify their claims against the game's resolution trace. Each printed mode must resolve in at least one successful test (CR 700.2). One resolution can cover multiple modes, including a multi-mode cast made with escalate or entwine. Any separate printed cost or keyword line still needs its own proof. A test of an unavailable mode can use `IsRestrictionCheck = true` so it appears in the proof without filling that mode's coverage. When a whole-line reader supports a modal ability, the record adds the family citation after the mode-specific tests have replayed successfully.

`TestGame` and the facade test harnesses attach the observer to each game they build during a replay. A modal test that builds a facade directly can attach it with `ModalProofReplay.Observe(facade.Game)` before play starts.

At three seats, each wording row requires coverage of every mode that uses its wording. `[ThreeSeatProof("Card", line, wording, 2)]` claims mode 2. A `[ThreeSeatCase]` can use `ModeArgument` to point to the zero-based choice in the theory arguments after the card name. The generator verifies it by replaying that case at three seats. If the header also uses the wording, a separate claim without a mode number must exercise the header in a game. The generated rows still show the printed line number and test names.

`Majik.Core.CardText` is the one reader of printed text (line-shape proof design, 6.1). `PrintedLines.Of(card)` gives a card's lines: line 0, then each paragraph with reminder text removed, except that a modal paragraph (the header and its bullets, CR 700.2) is one line with its modes as parts; each line carries its section (a mode, a level band, a Class level, a Saga chapter, a Case part, a per-mode cost). The done records, the three-seat table, the validation tables, the families and the ability catalog all number a card through it (`LineSplitter`, `RowNormaliser`, `NodeSplitter`), so their line numbers agree. A `[Validates]` or three-seat claim names a line by that number. The deck coverage check (`OracleLines.Classify`) cuts a permanent's rules text the same way, so a mode bullet is never judged as an ability of its own; it lists an instant's or sorcery's paragraphs one by one. MJKB12 fails the build when a game-path namespace (`Game`, `Rules`, `Stack`, `Zones`, `Effects`, `Combat`, `Layers`, `Targeting`, `Payments`, `StateMachine`) refers to the namespace: a game runs from committed definitions, never from Oracle text.


Each printed part carries the Station, numeric threshold and multiline quotation context from its face. `LineText.UnconditionalParagraph` uses that context when a reader looks up the complete record text. For a continuation of a quotation, it compares the text up to the closing mark. If the same text names a standalone occurrence and a detached modal or section body, a text-only lookup refuses it. Repeated unrestricted occurrences keep their own line numbers.

For a nonmana trigger or activation under a station symbol (CR 722.2a), the constructed and unbuilt guards
compare the installed child at the printed charge threshold. Activations use the same installed comparison
for cost, timing, targets and effect as ordinary activations. The constructed definition comparison checks
the joined symbol, including its creature box and ordered children. The station family requires a named game
when a symbol grants an inner reading that no ordinary card proves.

A header that chooses an anchor word as the permanent enters stays grouped with its linked bullet paragraphs (CR 614.12c, 607.2m). The catalog labels those paragraphs as anchors. Their proof plays both entry choices and the corresponding abilities. The modal resolution trace covers modes chosen for spells and abilities on the stack (CR 700.2).

### L11 reading cohort (#5382)

The pilot measures the union of the current crude split and the original occurrence list from PR #5427 at `2984aeadb`. The frozen `NodePilot/part1-lines.tsv` contains the source name, printed line number, type line, printed text and original grouping key from that revision’s `PilotSlice.CrudeLines`, in ordinal card and printed-line order. It contains 1,031 occurrences on 963 cards. A format change, an erratum or a change to catalog normalization cannot remove an original occurrence. A distinct self-normalized line counts only when **every** occurrence parses and its tree renders in a fresh session to that occurrence’s exact printed text. Report occurrence coverage alongside distinct-line coverage. Generated games, mutation sensitivity and the six scenarios have separate acceptance tests.

The L11 target reader compiles a battlefield filter and a source-exclusion rule. Its baseline grants the activation to a bearer matching the other printed restrictions, then checks the offered candidates and tests legal and illegal activations. The renderer reconstructs each target from the executable terms. The per-card arrangement carries the printed face and section. Level symbols supply their printed base P/T and activations as the live level counter count crosses the thresholds (CR 711.2a, 711.2b).

The source data for missing or changed occurrences is reproducible with `python scripts/pilot-cohort-faces.py`, which reads the original Git seed. `Majik.Core.Api.Tests/NodePilot/unread.tsv` records the unread grouping keys, their occurrence counts, the component the grammar refused and the issue owning that mechanism. Regenerate it with `MAJIK_UPDATE_PILOT_UNREAD=1 tools/test-slot.sh -- dotnet test Majik.Core.Api.Tests --no-build --filter FullyQualifiedName~EveryUnreadGroupingKey`. The guard compares the generated rows against the checked-in table.
