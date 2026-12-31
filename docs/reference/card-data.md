# Card data

The card pool, the loader, how a card gets its behaviour, legality, and keyword parsing. The rules an agent must follow are in `CLAUDE.md`; this file is the detail. Edit this file, not `CLAUDE.md`, when a change alters what it says.

The engine reads its pool (every card that at least one supported format lets into a deck, legal or restricted: Commander, Modern, Vintage, Standard, Pioneer, Pauper, Legacy; a card all of them ban or lack, such as Conspiracy, ante and dexterity cards, is left out by `CardPoolRule`; #5428, #4677, #4700, #4882) from a gzipped JSON resource embedded in `Majik.Core`:

- **Resource:** `Majik.Core/CardData/Embedded/modern-cards.json.gz` (its row count is the total for `cards wholly read` in the summary from `tools/catalog.sh`; `cards playable` leaves out reversible printings). The format is `Majik.Core/CardData/CardSeed.cs`, shared by the loader and the exporter: the printed fields, plus `oracleId`, `firstSet`, `firstReleased`, `latestSet`, `layout`, `keywords`, `legalities`, `joinedPool` (the date of the refresh that added the row) and, for multi-faced cards, `faces`. The added fields describe the card for tools, clients and the deck check; no rule of play reads them (`CardEntity.ScryfallKeywords` is not `CardEntity.Keywords`), except the rule for new cards below.
- **Loader:** `Majik.Core/CardData/EmbeddedCardRepository.cs` — the only `ICardRepository` implementation. Reads the gzipped JSON into an in-memory `Dictionary<string, CardEntity>` once at startup. No database, no HTTP hop.
- **Is a card playable?** One answer. A game of two players lets a card be cast or played exactly when `CardEntity.IsImplemented` is true, `repo.IsImplemented(name)` / `repo.Search(q, implementedOnly: true, …)` find it, `CardImplementation.RefusalOf(name)` is null and `CardPlayability.RefusedIn` does not name it (`CardRecordGuardTests` holds them equal over the whole pool). It is worked out from the refusal lists and the done record, the first time it is asked. A game of three or more seats refuses more: ask `CardPlayability.RefusedIn(names, repo, seats)` or `DeckCheck.Problems(…, seats)`.
- **Count playable cards** with one command, and quote its `cards playable` line in every report: `tools/catalog.sh`. It counts each card once: a reversible printing (`Terror // Terror`, `CardEntity.IsAnotherPrinting`) plays as its card and is left out of both the figure and the total, so the search lists a few more rows than the figure. Do not count from `DeckCheck.Problems`: it names a refused two-faced card by its front face, so a count by full name takes that card for playable.
- **`HasRules` is not "playable":** `CardEntity.HasRules` says the engine has a factory for the card and no list refuses it by name (`Majik.Core/CardData/ImplementedCardNames.cs`), proved or not. Sweeps and guards over the engine's cards read it (`repo.SearchWithRules()`, `repo.HasRules(name)`). Neither value is stored in the seed.
- **New cards are not playable without a definition** (`Majik.Core/CardData/NewCards.cs`, #4633): a card first released after 2026-06-23, or added by a later refresh, is refused by `CardImplementation.IsPlayable` until it has one, however much of its text the binders pick up. Nothing is listed by hand.

Because `HasRules` and `IsImplemented` are computed from code, **a card PR that only adds a `[CardName]` factory does NOT need to regenerate `modern-cards.json.gz`**. This deliberately ends the binary-seed merge-conflict treadmill (every regen used to conflict with every other open card PR). Only regenerate the seed on a **Scryfall data refresh** (new cards / errata).

To refresh from a Scryfall bulk export (`default_cards`; download it outside the repository):

```bash
dotnet run --project Majik.Console -- export-modern-cards <path-to-bulk-file> \
  --diff Majik.Core/CardData/Embedded/modern-cards.json.gz --report <path-outside-the-repo>/seed-diff
```

`Majik.Console/Commands/ExportModernCardsCommand.cs` reads JSON Lines or a JSON array (gzipped or not), keeps the cards `CardPoolRule` keeps (the one place the rule is written), dedupes by name (highest `released_at` wins), writes the gzipped JSON, round-trips it through `EmbeddedCardRepository` as a sanity check, and with `--diff` writes the Markdown and TSV report (matched by Oracle id) for the refresh PR. A card banned in one supported format and legal or restricted in another stays. `export-modern-cards --filter-seed <seed>` applies the rule to a seed's own stored legalities, with no download (#5428). A sticker sheet is dropped, because it is not a card (CR 123.2). Commit the regenerated `.json.gz` (only needed on a data refresh, not per card PR).

For text-built permanents with multiple printed activations and no authoritative factory, `OracleActivatedAbilityBinder.BindPrinted` reads each unconditional pump or keyword activation separately (CR 113.2c, 602.1). A line accepted by the activated-frame grammar builds the same cost, targets and effect as a definition. The printed line labels the choice, including when two choices share a mana cost. The self-pump reader also handles restrictions and calculated values outside the grammar. Zone and keyword binders supply abilities such as channel, saddle and unearth alongside these choices.

The ordinary trigger binder (`OracleTriggeredAbilityBinder`) scans the card's own paragraphs through `LineSplitter.OwnAbilityLines` (#5983). The splitter removes reminder text (CR 207.2a), a quoted ability belongs to the object it is given to, and a line of a section holds only in its state. Modal triggers are built through paths that carry the mode choice (CR 700.2, 603.3c). `KeywordTriggers` binds keyword triggers from their keyword lines. `QuotedAndReminderTriggerGuardTests` checks paragraph ownership over the pool.

`PrintedLines.Of` keeps the source card and its text inputs with the numbered occurrences it classifies. Exact readers check that the supplied occurrence belongs to that classification and that the card's text inputs are current (CR 113.2c). Repeated wording retains a separate occurrence at each printed position.

The vanilla-shell classifier ignores reminder text when it checks whether an abilityless permanent has rules text (CR 207.2a). A snow mana cost still requires a unit from a snow source (CR 107.4h). An unconditional tapped-entry paragraph can use `EntersTappedDef` to install the permanent's own replacement during deck build (CR 614.1c, 614.12).

The cast row reads the same spell kinds for “you,” “an opponent” and “a player.” It uses the spell on the stack as cast (CR 601.2i, 708.4). The caster of an opponent or any-player trigger can be the instruction's “that player.” The opponent check uses the ability's current controller and the game's teams (CR 102.2–4, 109.5, 603.3a).

The trigger product reads a combat restriction on the source, the entrant or each legal target in a single target slot. A pump and evasion with the same subject share one instruction. A restriction takes effect on resolution and expires in cleanup. A block already declared stands (CR 509.1b, 509.1h, 514.2, 611.2a).

In joined instructions, “it” in a later step refers to the single object an earlier step changed, however the steps are joined; a draw, life or scry between them changes nothing about it (CR 608.2c). A counter on the source therefore makes the source the subject of the next sentence even when a different permanent entered. An ambiguous subject or a target without a matching reference is refused. Each step still has to accept the event and its targets.

Surrak and Goreclaw uses the filtered entry frame to name the exact nontoken creature that entered. The counter placement and temporary haste resolve in printed order on that incarnation. The haste instruction still applies if counter placement is prevented (CR 400.7, 603.6a, 608.2c, 609.3). Its static keyword grant uses the live creature group with the source excluded (CR 109.5, 611.3a, 613.1f).

Declared-attacker triggers record each matching attacker and its assigned defender as the attack is declared (CR 508.3a, 508.5, 508.7a). An Equipment or Aura watches the creature it was attached to at that declaration. Moving the attachment does not change the recorded creature. If the attacker leaves and returns, effects that need the original permanent skip the new object (CR 400.7). Instructions that ask for the attacker's controller use its controller at resolution or last known information (CR 608.2h). Both bots use the same characteristic checks to forecast eligible attackers' bonuses and the cards an opponent can draw from an attack.



The proof records and admission lists are embedded in `Majik.DefinitionPack.dll`.
`Majik.Core.dll` contains the pool and the legacy JSON cards. The pack project also embeds
`Majik.Core.CardData.definitions.pack` from `CardData/Defined/Generated/*.def.json`.
The same build tool can write a pack from a UTF-8 list of input paths, one per line.

## Legality is per format

Each row carries Scryfall's `legalities` per format (`CardEntity.Legalities`; read it through `LegalityIn(GameFormat)`). A game has a format (`GameOptions.Format`, `GameFacade.Format`; Modern by default). Legality is deck construction: `Majik.Core.Rules.DeckValidator` checks it and `Majik.Core.Api.DeckCheck`, which a client runs before building a game, adds the cards the engine cannot play. `GameFacade.Create` checks no deck and no rule of play refuses a card for its legality.

How a deck of a format is built is data too: `GameFormat.DeckRules()` (`DeckRules`: size, copy limit, whether the deck has a commander), which `DeckValidator` reads. Commander (`GameFormat.Commander`, CR 903.3 to 903.5, 702.124) is one such set: a deck list marks its commander or partner pair (`DeckListEntry.IsCommander`), and the check holds every card to their colour identity. Colour identity is card data, `CardEntity.Identity`, read once from the seed's `colorIdentity`; `ColorIdentityByRuleTests` recomputes it by rule over the pool. Banned cards are the seed's `commander` legality (Mana Crypt is refused, Sol Ring is not), and the pool holds the cards only Commander has (#4882); an Attraction card is no card of a deck (CR 718.2), and a sticker sheet is not a card, so the exporter leaves it out (CR 123.2). Do not add a second deck check for a format: add its `DeckRules`.

## Adding card behaviour

- **Definition (data, L5 #4623):** a card the definition records can say is a `public static CardDefinition Definition { get; }` on a `partial` `[CardName]` class in `Majik.Core/CardData/Defined/<CardName>.cs` (namespace `Majik.Core.CardData.Defined`; the 20 pilot cards, four of them in their old factory class, are the examples), written with `CardDefinition.Creature(...)`/`Instant(...)` and the node records of `Majik.Core/Definitions/`. It is built by `DefinitionBuild.Build` and nothing else: the binders, templates, JSON loader and cast-time lookup refuse it, and a class with a `Definition` and a hand-written `Create` or `Define()` fails the build (MJK006). The generator makes `Create(Player)` and the registry entry. A card whose lines need a node, a frame or a layout that does not exist yet is not defined by hand-built code: the first slice that needs it adds it with its game. A definition's static ability is an `AbilityDef.Static`, made live by `DefinitionBuild` while the permanent is on the battlefield and has it (CR 604.1, 611.3a, 707.2). The frame accepts one fixed layer 7c power and toughness change and one added-keyword change (layer 6) in one effect, each applied in its own layer (CR 613.1f, 613.4c, 613.6; #5940): the keywords are plain ones that work from their marker alone (no number, no triggered or counted keyword; `GrantedAbility.WorksFromItsMarker`), and a selector that reads abilities with an ability part is refused (CR 613.8, #3890). A selector or amount that reads power or toughness can depend on another 7c effect (CR 613.8) and is refused pending #5949.
- <a id="generated-definitions"></a>**Generated definition (#5893):** a card whose printed lines are all read whole by [whole-line families](../../Majik.Core/CardText/WholeLineFamily.cs) that have a definition form (`WholeLineFamily.Define`) is not written by hand. `dotnet run --project Majik.Console -- generate-definitions` writes `Majik.Core/CardData/Defined/Generated/<Class>.def.json` from the card data: `--card <name>`, `--family <id> --awaiting` or `--line0 --awaiting` (new cards without rules text) choose the cards, `--existing` rewrites every file and deletes one that no longer generates, `--check` writes nothing and fails on a difference, and the report names each refused card with its reason. Do not edit a generated file: `GeneratedDefinitionGuardTests` fails on a file that differs from the command's output, a printed line no family claims, or an ability the text does not print. `tools/pr-refresh.sh --regenerate <PR>` rewrites the folder. A new family gets a definition form by overriding `Define` and writes it with its own writer ([each family writes its own abilities](#family-definition-writers)); then its cards are generated and given their records in the same pull request. A card the generator can write gets no new hand-written factory or definition: `HandWrittenCopyGuardTests` lets the ones on `main` only be removed.

  The per-card checks give each generated card a fresh name with the same self-references and compare its definition bytes after restoring the names. `fixed-reader-values.tsv` lists the values that no reader varies, and only falls: a new one needs a growth row ([counts that only fall](generated-tables.md)). `tools/catalog.sh` records how many playable cards' text can generate a new card.

  Packed definitions are indexed on demand by `GeneratedCardInventory`. Use it for names and
  generated file keys, and use `NamedCardFactory` for the declaration and context routes, which also
  include hand-written cards. The pack index is the source of the generated entries. Don't list the engine's types to
  read `[CardName]` yourself: `GeneratedCardReferencesGuardTests` fails on it.
- <a id="releasable-cards"></a>**Releasing cards that are already read.** A family change can leave a refused card with every printed line read and no definition: nothing else names it. `tools/catalog.sh --releasable` lists those cards (class `generate`: every line is claimed already; class `line not claimed`: the lines a family reads but does not claim yet, which includes a proof that claims only a card with a definition, and the refusal the card gives today). Release them in batches a review can read: `generate-definitions --card <name>...`, write the records (`MAJIK_UPDATE_CARD_RECORDS=1`, filter `CardRecordGuardTests`), add the names to a new file in `Majik.Core.Api.Tests/Definitions/released-cards/` (`ReleasedCardsAtFourSeatsInAGameTests` plays each at four seats; `WholeCardInAGame` at two), and read every printed line of each card against its definition. A card whose record stays incomplete, that `WholeCardInAGame` cannot play whole, or whose family keeps a table of its cards without it, gets no definition. Run [`tools/release-cohort.sh`](generated-tables.md#release-inventories) after generating the records to refresh the cohort's inventories and surface cases that need a decision.
- <a id="releasable-check"></a>**Cards a merge completed.** Two changes can together complete a card neither completes alone. A pull request defines the cards of its own plan. If the merged card has no definition or record and no test names it, it stays refused on `main` until release (`FamilyCards`, `LineFamilyGuardTests.ACardOnlyAMergeCompletes_WaitsForItsRelease`). A card already proved on `main` can be built from text that the generator cannot write. `CardRecordGuardTests` checks deleted records against the merge base so that an unchanged card keeps its complete record even when the release report cannot list it. `.github/workflows/releasable-cards.yml` runs `tools/catalog.sh --releasable --check` daily (and by hand) and goes red for a card of class `generate` that is not on `Majik.Core.Api.Tests/Definitions/releasable-held.tsv`; class `line not claimed` is listed only. It is also red for a held row without a reason and for a report that cannot be read or names no card (once nothing at all is left to release, delete the check). Release the named cards as one batch, by the steps above, or add a row (card, the reason) for one that cannot be released yet. It is never a pull request check.

  `GeneratedSourceReviewGuardTests` checks that string values are builder data. It walks the decoded records of every
  stored definition (`GeneratedDataReview`), and reads the C# export of the writer (`generate-definitions --form cs`) as
  source. There it uses the constructor or builder
  receiver and the declared parameter to decide which vocabulary applies, resolving explicit argument names first.
  Mana costs and tap-mana outputs have separate destinations. A string sequence must contain string literals throughout.
  An exported file's name and class must identify the same exact printed card as its `CardName` constant.
  A `Seq.Of(...)` keyword list is valid only in an approved keyword parameter. The card supplies the context for its
  self-references and printed ability labels. Writer fixtures run the same review on the emitted source in memory.
- <a id="generated-classes"></a>**Generated Class (CR 717):** a card of the `class` layout is read by its whole sections (`ClassSectionSource`), never line by line, since a level bar owns the lines under it. It is written only when `PrintedClassAndCaseFaces` reads every printed line once, its levels are in order and each record has a spelling (`FrameDef.SourceIn`). No family claims its lines: its done record holds a game for each.
- <a id="family-definition-writers"></a>**Each family writes its own abilities (#6076).** `DefinitionSource` writes only the file's envelope (header, imports, class, card characteristics); the C# of an ability comes from the family that defines it, so a family pull request never edits a file another family's pull request edits.
  - Fixed predefined-token creation on entry keeps its whole-line citation. Generated cards use the shared triggered frame and `EffectDef.CreatePredefinedTokens` (CR 603.6a and 111.10).
  - The “Target player creates” spell instruction uses a player target slot on `EffectDef.CreatePredefinedTokens`.
    The spell fixes the count in its own resolution context. The still-legal player creates and owns the batch
    and orders applicable replacements (CR 111.2, 608.2b, 614.16, 616.1). Each modal occurrence has its own slot
    (CR 115.3, 700.2c).
  - *Placement.* In the family's own file, next to `Define`, implement `IAbilitySourceWriter` explicitly: `AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)`. It is pure (no state, no side effects) and returns the builder call without its leading dot, or null for an ability that is not the family's shape; `AbilitySourceCall.Needing(call, namespaces...)` adds the namespaces the call needs beyond `Majik.Core.Definitions`. Discovery finds it with the family (`NodeFamilyRegistry`): there is no list to add to and no shared file to edit. Spell numbers and strings with `DefinitionLiterals` (`Literal`, `Number`, `SelfReference`), never with the current culture.
  - *A new shape or an existing one.* A family whose `Define` makes a shape no family writes gets a writer. A family that makes a shape another family writes (a keyword marker, an equip cost) has none and reuses the other's: the markers of every keyword family are written by `CombatKeywordFamily`, for example. Two writers for one shape are an error, not a choice.
  - Counted tap mana uses the same tap-for-mana reader and frame as fixed output. Its quantity must be stable during payment. The player chooses one color for the full output, which resolves immediately (CR 106.4, 605.3b, 608.2h). Battlefront is retained in the printed reading (CR 207.2c).
  - *A spell ability (#5990).* A family whose line is the whole spell ability of an instant or a sorcery (CR 113.3a) overrides `WholeLineFamily.DefineSpell(reading)`, which returns the one `SpellDef` the line stands for (and leaves `Define` null): a reading gives the generator abilities or one spell, never both (the generator throws on both). The generator keeps one spell per face and refuses a second with its line number, and refuses a spell on a face that is not an instant or a sorcery. The family writes the spell in the same file, next to `DefineSpell`: `AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)` returns the builder's `Spell(...)` call (no leading dot). `DefinitionSource` writes it after the abilities through `AbilitySource.WriteSpell`, with the same exactly-one-writer rule; `ReaderGuardTests.EveryAbilityAFamilyDefines_HasExactlyOneWriter` covers spells as well as abilities. A family that defines only abilities leaves the spell method as the interface has it, and a family of one spell leaves the ability method.
  - *A new spell paragraph* derives from `SpellLineFamily`, the shared frame: it owns the card shape, the citation, the definition and its C#, and reads a paragraph beside the card's other lines. The family supplies the instruction (`Candidate`, `ReadInstruction`, `Accepts`, `PartitionOfFrame`) and names in `Earlier` the narrower families that own a line first. A paragraph is read only when its effect prints back as every word of it (`Render`), and an X only where the cost has {X}. `SpellLineFamilyGuardTests` refuses a new spell family outside the frame. A new instruction with no family of its own is a row of `InstructionSpellFamily`: one file under `CardText/Families/SpellInstructionRows/`, with its games under the row's id. Several spell paragraphs of a card make one spell in printed order (`SpellParagraphs`, CR 608.2c): a paragraph with targets composes only when its family can read it again in the shared session (`ISpellParagraph`), one without targets composes as read, and one that leans on another never does.
  - *The printed line of an activated frame (#6145).* A family that defines an `ActivatedAbilityDef` also implements `string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability)` next to its writer: the line the frame prints as, without a face name, only for exactly the frames the family defines (null for any other). `ActivatedAbilityDef.Bind` asks `AbilitySource.PrintedLine` (one family, or an error naming two) and names no family; the line is the ability's label, which keys its once-each-turn count (CR 602.5b), so it stays the same bytes. When adding a label to an activation whose effect previously used the fallback description, implement `IAbilitySourceWriter.LabelOnly` as true to preserve stack and event text. The stack already supplies the activation cost. `ReaderGuardTests.EveryActivationAFamilyDefines_PrintsItsLine` fails, naming card, line and family, for a family that defines a frame and prints none; `ActivatedFrameBindGuardTests` fails if `Bind` names a family again.
  - *The restriction of an activated frame (#6145).* `ActivatedFrameFamily` reads a final "Activate only ..." sentence into `TimingDef` (a window and a use limit, CR 602.5b, 602.5d), and `ActivationRestrictionText` holds its words for reading and printing. A sentence it does not read refuses the whole line. A family that takes a frame therefore tests `Timing`: the same costs and effect with another timing is another line. A new window or limit is a value of `TimingDef`, judged by `ActivationLegality.Check`; do not strip the sentence in a family. A condition ("Activate only if you control a creature with power 4 or greater", CR 602.5b, #6545) is `TimingDef.If`, a `ConditionDef` read by the condition families and printed back by them; `TimingDef.ConditionFirst` keeps the printed clause order ("if X and only as a sorcery" or "as a sorcery and only if X"), and a condition between two other clauses is not read. `ActivatedAbility.CanActivateNow` asks it, for the activating player as "you" and the object that has the ability now, as the ability is offered, activated and paid with; it is no intervening "if", so it is never asked again on the stack (CR 603.4). The gate is that one judge, so a copy, a re-sourced or granted ability and a fork each ask their own board: no condition keeps the object it was made for. A family that takes a frame and does not read the condition tests `Timing.If` (a conditioned line is another line), and an ability word (CR 207.2c) is kept only before a condition (`ActivatedFrameFamily.ConditionWords`). A condition about what you control is a leaf of `ObjectFilter` read by the engine's view and by `LiveDefinition`, which lists it in each of its switches that lists `PowerCompared`: "creatures you control have total power N or greater" (`ConditionDef.CreaturesYouControlTotalPower`, `ObjectFilter.YouControlTotalPower`, CR 107.1b) adds the layered powers of your creatures as they are, a negative one included, and reads types, power and controller so that a power change in its sublayer is one it depends on (CR 613.8a). The mana-ability slot (`TapManaDef`) is a separate step of #6545.
  - *Converting an older branch.* Save its changes to the shared writer and tests before taking the new envelope. If the family already has a writer, extend its existing `TryWriteAbility` and writer tests. Preserve its earlier cases and return imports separately for each successful case. Move any formatting helpers the old arm called with it, including special spellings such as `Affected.ThisObject.ThisCreature`. Keep changes to the reader and validation alongside the writer. Rebuild and check the old branch's generated files too.
  - *Exact matching.* Each ability of a card is written by exactly one family: the resolver (`AbilitySource`) asks every writer once and takes the one that returns a call. A writer tests the whole frame (the trigger, effect, targets and slots, duration, timing, flags) with the same equality the family's `Define` makes, never a part of it. Two writers for one ability fail with both family ids and type names, the card and the ability's index; an ability with no writer fails with the card, the index and the ability. Neither is a refusal of the card, and neither is a reason to delete its file. `ReaderGuardTests.EveryAbilityAFamilyDefines_HasExactlyOneWriter` resolves every ability that every family defines for every line it reads in the pool, including a family whose cards have no committed file yet. `DefinitionWriterGuardTests` fails a switch over an ability's shape, a test of an ability's type, or the name of a family in `DefinitionSource` or `AbilitySource`.
  - *Imports.* The file's `using` lines are the union, distinct and in ordinal order, of the envelope's (`Majik.Core.Definitions`; `Majik.Core.Cards.Types` for a second type, a supertype or a subtype; `Majik.Core.ValueObjects` for a color indicator) and the namespaces the writers of the card's abilities return. A family that does not write an ability adds none.
  - *Tests.* The cases of a family's writer are in `Majik.Core.Tests/CardText/Families/<Family>WriterTests.cs` (the helpers are `WriterTestKit`, `GeneratedFolder`): the written text, the near misses that have no writer (another selector, another number, a changed cost), and the card's declaration read back from the command's output. Generic layout, naming, byte-envelope and command tests stay in `DefinitionGeneratorTests` and `GenerateDefinitionsCommandTests`; do not append a family's case to either.
- <a id="record-examples"></a>**A record's example is its own file (#6085).** A new concrete type of definition data (anything that implements `IDefinitionData`, whatever its base) is covered by one small class in its own file, `Majik.Core.Tests/Definitions/Cases/<Outer><Type>Case.cs`, deriving `RecordCase<T>` ([testing](testing.md#record-examples)). A record added without one fails `DefinitionCaseRegistryTests` with the file to create; do not add a row to a list.
  - *Paired protection on Equipment.* The static-bonus family keeps the power and toughness change in layer 7c and adds each protection quality separately in layer 6. The reader uses the same quality parser as intrinsic protection. The grant follows the attachment and its timestamp (CR 613.7e, 702.16g).
  - *Regeneration.* After a family's change, `dotnet run --project Majik.Console -- generate-definitions --existing --check` must report no difference for the cards that already have a file; a new family's cards are written with `--family <id> --awaiting` or `--card <name>`. The command's help names no family.
  - *Definition text.* The command writes one UTF-8 LF `<ClassName>.def.json` per card. Use `--out <folder>` for exports.
    Use `--existing --check` to report drift without writing. Citations remain on the generated lines and in their proofs.
    See the [cutover guide](definition-cutover.md) for branches still using generated C#.
  - *Guards on what a definition says.* Read the declarations (`GeneratedCardInventory.Entries`, walked with
    `StoredDefinitionRecords.OfType<T>`), never the text of a generated file: a search for C# in that folder finds
    nothing once the files are data, and stays green. Plant the offence on a decoded definition.
  - *Reader cost.* Every family is asked every line of every card, so a whole-line family turns a line down before it builds a string. Declare what every line it reads holds, beside the reader: `protected override IReadOnlyList<string> RequiredWords { get; } = [" dies, draw "];` (case-sensitive, all of them, as printed). The shared reader asks for them first. `RequiredWordsGuardTests` reads the pool with the check bypassed and names a line the declaration hides, so a wording added later cannot be shut out unseen. `EveryGeneratorRefusalForCardsAwaitingDefinitionsHasAReason` measures the scan: a family may allocate 512 bytes for an average card (a frame that grows by rows has its own limit there), the whole scan 200 bytes for each family. It names the family that costs too much; with `--logger "console;verbosity=detailed"` it prints them all.
  - *Cost.* The writers are found once with the families. A card's file asks each writer once for each ability (A abilities x W writers); `DefinitionWriterMeasurements` (opt in with `MAJIK_WRITER_MEASURE=1`) reports whole-pool generation time, CPU and allocation.
- **Named factory:** create a class under `Majik.Core/CardData/Factories/` with `[CardName("Card Name")]`. `Majik.Core.SourceGen.NamedCardFactoryGenerator` wires it into the dispatch table at build time — no manual registration.
- **Spell template:** for plain-vanilla spells the binders under `Majik.Core/CardData/SpellTemplates/` may already cover the oracle text via regex; check there first before writing a named factory.
  - `DrawAndCreatePredefinedTokensTemplate` reads a whole sentence that joins a fixed draw to fixed predefined token creation. It uses the shared draw and token readers, then resolves the two effects in printed order (CR 608.2c). `PrintedAdditionalCost` attaches a printed discard cost to the cast (CR 601.2f–h).

A family's own text (what it reads, its rules, its games) is in the doc comments of its reader and proof classes, not in this file: [where a family's text goes](proofs.md#whole-line-family-proofs-l10-5380).

Controller words use the terms shared by targets and groups (CR 102.2–4, 109.5).
“An opponent controls” and “your opponents control” select objects controlled by the opposing side.
“You don't control” selects any object with a different controller, including a teammate's.
The live rules read the object's current controller when selecting recipients or rechecking a target (CR 608.2b–c).
Layer evaluation applies the same controller relationship to the team assignments held by its board snapshot (CR 613).

Pacifism and Rancor install their attached effects through `CardBuildContext.ContinuousEffectWhileOnBattlefield` (CR 611.3a). Pacifism's combat rules and Rancor's boost follow the current attachment. Rancor's departure trigger and Utopia Sprawl's mana trigger are bound by zone. `ChooseColorPermanentBinder` registers each declared as-enters color choice on the game's replacement bus for both lands and other permanents (CR 614.12). The entering controller chooses, independently of any reveal or tapped-entry replacement. The choice stays with the same permanent when control changes and ends when it leaves the battlefield (CR 400.7).

An accepted color stays with the entry when a concession causes the entry to retry (CR 614.12a, 800.4a). A land's linked mana abilities use the color chosen for their own pair of abilities (CR 607.2d, 607.5a). An undefined choice produces no mana (CR 106.5).

A draw-count trigger reads the drawing player's turn history as it checks
`CardDrawnEvent` (CR 121.2, 603.2). The history includes draws from earlier
in the turn, even before the permanent entered. A replaced draw produces no
draw event (CR 614.6). Abilities that act on the drawer record that player
on the firing so the stack entry retains them through resolution.

## Keyword parsing (data side, not gameplay)

A standalone keyword that represents one triggered ability can be read by
[TriggeredKeywordFamily](../../Majik.Core/CardText/Families/TriggeredKeywordFamily.cs)
when its entry in [KeywordTriggers](../../Majik.Core/Abilities/KeywordTriggers.cs)
takes no number and has no existing reader for keyword lists. The same entry supplies
the ability when a definition, a token or an effect gives that keyword. A keyword
with a typed trigger definition, such as mentor, uses the printed-trigger builder
for announcement, target checks and restoration in a copied game (CR 603.3d, 608.2b).

`Majik.Core/CardData/Parsing/`:
- `KeywordRegistry` — catalog of known keywords (Official / Parameterized / Custom / CardName).
- `KeywordParser` — lightweight tokenizer used by the binders to recognize keyword lines on Scryfall oracle text.

Per-card behaviour lives in the named factories under `Majik.Core/CardData/Factories/` (dispatched via `[CardName]` attributes + `Majik.Core.SourceGen`) and the spell templates under `Majik.Core/CardData/SpellTemplates/`.

### Printed faces on a built card

A deck card, sideboard card or card built by name carries its physical print in `Card.PrintedDefinition`. The definition key is the pool Oracle ID. Index `Faces` in seed order. Reversible printings resolve to the ordinary row with that Oracle ID, including the three Dragon/Omen printings. A game builds a reversible printing as that card, in every zone (`DeckCardShellBuilder.Build` follows the link): `Island // Island` is the card `Island`, and the three Dragon/Omen printings are the Adventure cards they print. No printing is a card of its own (#4469). A simulated copy of the game shares the record.

Flip printings (CR 710) build both halves through the face materializer. The battlefield object's flipped status selects its alternate name, types, text and stats. Its top half supplies its mana cost and colors. Copies carry both halves and select using the receiving permanent's own status. The missing-face ledger lists each unsupported printed paragraph.

`DefinitionBuild` handles the normal, transform, flip, modal double-faced, meld, Saga, Class and Case layouts; `DefinitionLayoutGuardTests` lists the pool's layouts it has no handler for, and that list only shrinks. A modal card is built as its front with both faces' abilities on their own face. The build adds no way to cast or play the back: the casting and land paths own that (#5485), and an instant or sorcery front is not an object that can enter the battlefield yet. A meld card is one printed face tied to its pair in `CardDefinition.Meld` (read from the card data, `MeldPairs`); the build refuses a meld card without its pair. The melded result is a card of its own, never a face of either front (CR 713.1). No meld action exists yet.

`Card.Definition` identifies a card whose behavior was built by L5. A factory or binder can carry the same printed fields while its existing implementation and proof gates govern play. Both routes use the same typed shell constructor. Physical printing comparisons and runtime characteristic comparisons run over the cards returned by the player deck build.

For a creature-to-creature transform print with the supported turn instructions, the deck build and definition build use the same face materializer. The reader supplies each ordinal's frames to the face materializer used by the normal build, copies and tokens. The missing-face ledger checks each transform paragraph against the pool row in face order. The face index records the source paragraph when a printed frame installs an ability. The guard compares the installed keyword, fixed mana outputs or typed activation with the printed instruction. An opaque registration needs a current real-game line proof. Unread text appears under its face and line, including the missing words in a partially registered keyword list. The playability gate still requires proof for every line.

The seed exporter preserves `color_indicator` separately from face colors, and reads printed defense on each face. The data refresh for #5481 matched the existing rows to the December 10, 2026 Scryfall Oracle Cards release by Oracle ID and face ordinal, and checked reversible rows against their individual printing IDs.

## Sagas

A Saga's chapter thresholds are abilities on the face that prints them. The
shared printed-line splitter supplies the numerals, including grouped chapters.
The five legacy effect bodies are a shrink-only baseline. A face with unread
chapter text stays refused until its body has a real-game proof (#3845).

`DefinitionBuild` reads every Saga face, of any layout, into data on the
definition (`PrintedSagaFaces`): one `ChapterDef` for each chapter line, with
the chapter numbers it names and the effect the grammar reads from it, read
ahead, and a Saga creature's keywords. `FaceDef.FinalChapter` is the greatest
number those lines name. A chapter whose effect the grammar cannot read is on
the card as an unread chapter: it still counts towards the final chapter
(CR 715.2d) and refuses the card. A read `ChapterDef` holds the effect and the
words the line calls its Saga by, along with any target slots. Its chapter
abilities carry a program (`TriggerProgram.OfChapter`), so a fork carries
the announced chapter and its targets. The trigger chooses its targets on
announcement and rechecks them on resolution (CR 603.3d, 608.2b).
A chapter with an optional target still goes on the stack when its controller
chooses none. Grouped numerals yield separate abilities, each with its own
choice of target (CR 603.3d, 715.2c). A Saga's controller sacrifices it only
after its last pending or stacked chapter leaves (CR 704.5s, 715.4). A delayed
return already created by a chapter can resolve after that sacrifice (CR 603.7).

Class and Case faces are read the same way, by the sections the line splitter
gives (`PrintedClassAndCaseFaces`). A `ClassLevelDef` is one level bar: its
level, its cost and the abilities under it (CR 717.2a); it feeds the one level
mechanism, `ClassState` and `ClassLevelUp`. A `CaseToSolveDef` is the "To solve"
line and its `ConditionDef`; it is the one way a permanent becomes solved
(`Permanent.IsSolved`, CR 720.3a). A `CaseSolvedDef` is the "Solved" section.
The permanent has a section's abilities only at that level or higher, or while
solved, and none of them once it has lost its abilities (`SectionGate`). Level
and solved belong to the permanent: neither is copied, and a new object has
neither. A line or condition the grammar cannot read refuses the card (#5544).
A section cannot hold a static or replacement ability yet (#5544).

Lore is a named counter kind. EntryCounters adds it to the incoming Saga
through the ordinary counter replacements (CR 122.6, 715.3a). Precombat main
adds it through CountersService as a turn-based action (CR 715.3c). Chapter
abilities match the committed counter event and use the ordinary trigger
queue and stack (CR 603.3, 715.2b). The sacrifice check uses the current
final chapter and the live pending and stack entries for that battlefield
object (CR 715.4, 704.5s). The facade exposes the counter kind as Lore.

An awaited entry asks for the starting chapter when the Saga has read ahead.
A synchronous entry cannot ask and throws. The ten printed read-ahead Sagas are
not refused for it: `SagaEntryRouteGuardTests` fails when a playable card can
reach one through a synchronous site, or has text that reaches a noncreature
enchantment with neither a game proving that its route asks nor a reason why no
Saga can take it. They stay refused while a chapter is unproved. Barbara Wright,
which grants read ahead to Saga creatures too, stays refused (#4801). Replay requires the original engine build. Snapshots and standalone log
recovery check the saved module identities of the engine and its API before
creating a game, including when the log is empty.

## Compiled and packed declarations

The named card catalog serves compiled declarations and the indexed definitions in
`Majik.Core.CardData.definitions.pack` from the card data assembly. The catalog checks the index checksum and rejects names
that overlap a compiled registration before serving cards. Packed class keys are unique without regard to case and can
share a spelling with a compiled type. C# exports also check for compiled type name collisions. Names and class keys
come from the index, which also holds a checksum of each text. A first lookup checks and
decodes its declaration and caches either the definition or the error. A damaged index
stops every card, a damaged text only its own. Builds use that shared declaration with the game's card build context.

The schema guard also writes a declaration to UTF-8 JSON and reads it back through
the game's typed reader. Version 1 has a `version`, `classKey`, `name`
and `definition` envelope. Object variants put `$type` first and use a slot-relative tag.
A record's constructor or factory orders its members, followed by its init members.
Members at their schema defaults are omitted. A line has up to 110 columns: scalars and lists of
scalars fill it, and each nested record has lines of its own. The guard checks that the read value has
the same parts and rewrites to the same bytes.

A normal positional record needs its existing record case. An irregular shape declares
its projection and reconstruction next to the type using the definition metadata.
When a tag or member name changes, regenerate any affected definition text. The reader
reports malformed input with the card name, member path and byte offset. This guard
uses in-memory text. The generator writes the committed definition data.

## Naming generated cards in tests

When a test needs the authored definition of a generated card, use its printed name with
`RequiredCard.Definition(name)`. Use `RequiredCard.Build<T>(name, owner)` to build a fresh card of the required
type. Both helpers fail if the definition is missing. Writer tests can compare the authored definition
with the result of running the writer on the pool row.

A reveal-and-choose instruction makes the entire hand public before the controller chooses from the eligible cards. A search keeps its view with the searcher, including when the eligible list is empty. A permission to play a card applies to the object that reached exile and ends at the printed time (CR 400.7, 514.2, 701.20a, 701.23a–b).

## Leveler definitions

A leveler has one printed face with its unmodified power and toughness. The generator reads level up as a
sorcery-speed activation that adds a level counter, then reads each level symbol with its inclusive bounds,
power and toughness box, and conditional abilities (Rules 702.87a and 711.2). A symbol's children use the
ordinary ability readers within their section. Each printed occurrence needs its own real-game proof.
An unread or misplaced line prevents generation of the entire face.

## Replacing a hand-written factory

The old construction routes only lose names. `LegacyCardRouteGuardTests` compares each route with the merge base and audits what a deck actually builds. A card that becomes playable has a generated definition by then: an old factory fails the guard, and so does the shared text binding, which keeps only the cards it already plays. Remove the old factory, and its data file in `CardData/Cards`, when moving the card, including for lands that a deck already builds from text.

Engine code outside a factory may not name a card, whether it compares the name, lists it or keeps it in a constant. A file that only refuses or lists cards is named in the guard (`NamesWithoutARoute`).

Add or extend a line family when printed text has no definition form. An exception in `old-card-route-exceptions.tsv` identifies the route, exact card name, exact printed rules line and an open Majik Project item for reading that line. The guard rejects the exception once a family supplies a definition form for the line. The admission check applies to every exception.

Build first (`tools/test-slot.sh -- dotnet build Majik.Console`, [builds](testing.md#builds)). `dotnet run --project Majik.Console --no-build -- replace-factories --report` shows whether each factory can be replaced. It reports unread lines, references to the factory or its JSON, and other refused cards registered in the same file. `--apply --cards <file> --compared <report>` writes the generated definition and removes the factory, its card JSON, its golden file and its rows in the hand-kept lists, one factory file at a time and whole or not at all. Before applying, compare the cohort on both routes: `MAJIK_COMPARE_CARDS=<file> MAJIK_COMPARE_OUT=<report>` on `RouteComparisonTests` plays scripted games at two and four seats with the card as built and as the definition builds it (`GameOptions.DefinitionOverrides`, which only tests set). It writes `same`, `differs` or `not-played` for each card (`not-played`: an ability no game used, or a card already built from a definition), and the differing lines to `<report>.details.txt`. `--apply` needs that report (`--compared <report>`) and refuses a card it does not name, and one that differs or was not played whole unless `--explained <file>` gives the reason, read against the printed text (card and reason, tab separated; the reasons go into the pull request). A factory file that registers several cards is replaced with all of them or not at all. Many family proofs play a card only once it has a definition, so claims are judged after the conversion: regenerate the records, then `GeneratedDefinitionGuardTests` names every converted line no family claims. `--claims <file>` (written by `ReplaceFactoriesClaimsTests`) refuses such lines up front.

A definition can give a card additional types, subtypes, and base size outside the battlefield (CR 113.6c, 604.3).
The card applies those characteristics when a zone or spell checks them, and copies of the spell keep them.
The battlefield object uses the face's printed characteristics and the layers that apply there (CR 707.2).
