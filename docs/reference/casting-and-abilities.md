# Casting, activating and abilities

The cast pipeline, activation, the priority offer, land plays, cancelling, and the shapes of abilities and effects. The rules an agent must follow are in `CLAUDE.md`; this file is the detail. Edit this file, not `CLAUDE.md`, when a change alters what it says.

## Casting a spell (CR 601.2)

`Majik.Core/Game/Casting/CastPipeline.cs` is the one way a spell is cast: one `ICastStage` per step 601.2a to 601.2i, each passing a `CastProposal` on. A dispatcher hands `SpellCastFlow.CastAsync` the card, the announced costs and a `CastPayment`; it computes no total and asks for no payment itself. The total is locked in at 601.2f, after targets. The player chooses mana abilities in 601.2g, then chooses the remaining objects and pays the locked total in 601.2h (`CastPipelineGuardTests`). A stage that changes the game records how to undo it in the `ProposalJournal`; any refusal reverses the journal and publishes `CastReversedEvent`, naming what CR 732.1 does not let it take back (`ProducedMana.Reverse` is the one mana-ability reversal, for casts and activations). A new cost of casting is an `IAdditionalCost` added in 601.2b (`IAddsManaToTotalCost` when it is mana, `IPaysPartOfTotal` when it pays part of the total), never a second payment.

The casting journal shares the dispatcher's checkpoint for the physical card. Reversal restores that card and any live reveal before it publishes `CastReversedEvent`, including when a modal back face stood in for the card (CR 712.8a, 732.1). A shuffle after reversal ends the reveal and leaves the new object in its shuffled position (CR 701.20d).

Discover binds its resolving cast permission to the face-up exile incarnation (CR 400.7, 608.2g, 701.57a). The cast checkpoint checks it after the choice of ways, after announcement, and before committing the spell. Reversal leaves a later incarnation in its current zone.

A Discover follow-up receives the discovered card's mana value after the cast or hand choice, the random bottom move, and the completion event. A spell cast this way supplies its chosen face's value through its exact stack entry, with the observed stack value as last-known information if it leaves. A card put into hand or returned with the misses uses its exile value. The follow-up's count is scoped to that instruction (CR 400.7h, 608.2c, 608.2h, 701.57c).

A printed battlefield cost adjustment is a `CostModifierDef`. Each occurrence materializes a `CostModifierAbility` through the frame host. At each quote `CostReduction.GetEffectiveCost` reads current abilities and the active player in the calling game (CR 601.2f, 118.7). Direct callers use the caster's attached game. An off-turn condition compares the caster with that active player, regardless of who controls the source. The locked payment survives a change of source.

For Monstrous Onslaught, the caster's greatest effective creature power caps the optional target request. `DamageDivisionSpec` reads the amount again when the caster announces the division, before mana abilities and payment (CR 107.1b, 601.2c–d). Resolution uses the assigned shares together, skipping illegal targets. Copies and redirects retain the shares in their original target positions (CR 115.7f, 120.4, 608.2b, 707.10).

A self-reduction reads the cast face and multiplies its printed generic amount by a `CostAmount`. Scoped zone counts can check a threshold, presence, or absence on an individual opponent's board. Distinct type masks collapse duplicates for domain and graveyard counts. The quote reuses equal reads within the calculation (CR 601.2f) and rereads the current position for the next offer.

`CostModifierFamily` reads and renders complete generic reduction clauses for spells the source's controller casts. The filter reads the proposed spell's types, subtypes, colors and creature power, including the selected face (CR 109.5, 601.2a, 715.3b). A union applies the printed amount once. Separate occurrences each contribute to the total (CR 601.2f).

The power read for a proposed creature spell uses the initial 2/2 for a face-down cast and the announced face's own characteristics otherwise. A characteristic-defining ability reads the caster and excludes the proposed spell from its origin-zone counts, including during an offer that has made no zone move (CR 208.2a, 601.2a, 604.3, 708.2).

A reduction that reads its source's state stays a `CostModifierDef`. "Spells you cast of the chosen type" is the linked pair of an `AsEntersChoiceDef` for a card type and the `ChosenType` filter, which reads the choice on the source object at each quote (CR 607.2d, 614.12). A reduction printed under a Class level bar is added with its section's `SectionGate`, so the permanent has it only at that level (CR 716.2a).

A price that reads the turn so far is the same `CostModifierDef` with a `CostAmount.SpellsCast`: how many spells of one kind the caster has cast this turn, counted or tested against a minimum ("if you've cast") or an exact count ("the first … each turn"). A spell is counted once it is cast, so never for itself, whether or not it is countered; a copy that was never cast is not counted (CR 601.2i, 707.10). A spell's own reduction can take coloured symbols too (`CostPips`); what the cost does not hold comes off generic mana (CR 118.7). A copy of a game starts from the running game's tally, so a bot's fork quotes as the live game does.

"Each card you've cycled or discarded this turn" is `CostAmount.CardsDiscarded` (Hollow One). A discard is made only by `Fx.DiscardCard` (`DiscardChoice` asks which card; `DiscardChoice.Together` takes cards there is no choice about), and the turn counts its `DiscardedEvent`, wherever the card went (CR 701.9a, 702.29a, 702.35a). Code that moves a hand card to a graveyard itself is not counted; `DiscardChoiceGuardTests` keeps such sites from rising. The cards discarded in one `ZoneService` simultaneous scope (one instruction, the cleanup step's excess, "each player discards") share one `SimultaneousDiscards` (`DiscardedEvent.Together`), complete before the first is announced. A "whenever … discard one or more cards" ability watches the discard through `Triggers.YouDiscardOneOrMore` or `Triggers.OneOrMorePlayersDiscard`, never a move to a graveyard: it fires once for each discarding player, or once in all for "one or more players", and "that many" is `rc.TriggeringAmount` (CR 603.2c, 603.10).

A "those cards" effect reads `rc.TriggeringObjects`, which `YouDiscardOneOrMore` records once per firing with the object identities the discard made. Conspiracy Theorist offers only the named nonland cards that are still the same objects in the graveyard (CR 400.7, 608.2h).

A per-card "whenever you discard a card" or "an opponent discards a card" uses `Triggers.YouDiscard` or `Triggers.AnOpponentDiscards`; "that card" is `rc.TriggeringObject`, and an effect that takes it from the graveyard checks `rc.TriggeringCardHasStayedIn`, since a card madness or a replacement sent elsewhere is not there (CR 400.7, 702.35a). `DiscardTriggerGuardTests` refuses a hand-to-graveyard predicate.

Filtered discard and sacrifice use the same selection in activation, additional casting, ward, and payments during resolution. An object filter sees the payer and the source, with the card's own characteristics in hand and its effective characteristics on the battlefield (CR 118.3, 701.9, 701.21). A selection may have a count, distinct slots with separate filters, and requirements on the group's names or total power. The planner reserves distinct objects across parts of the total, including mana abilities that fund it. A sequential prompt offers only objects that leave a legal way to finish the payment. The payer alone sees the hand choices. Payment rechecks the chosen object references and moves the group together. Sacrifice eligibility goes through `SacrificeChoice.CanSacrifice`.

An activated ability pays all of its costs as it is activated (CR 602.2b applying 601.2h) and resolves on its own (CR 113.7a): what it does as it resolves never repeats a cost. The source may have come back as a new object (CR 400.7), may be under another player's control (CR 109.5), and a copy of the ability pays nothing (CR 707.10), so an effect reads "you" with `ResolutionContext.YouOf`, and a cost that moved the source is not moved again by a zone check or an incarnation check. `Definitions/Frames/ArtifactSacrificeDraw.cs` builds the fixed draw after any printed mana and tap costs and the sacrifice of that exact source. The ability draws for its controller when it resolves, and countering it leaves the costs paid (CR 109.5, 118.12, 121.1).

Each occurrence in the locked total has its own nomination, even when two occurrences share a cost definition. Mana abilities use their own objects at CR 601.2g. The payer chooses the remaining objects at CR 601.2h. After each mana ability resolves, the remaining mana sources must still be the same objects (CR 400.7, 605.3a). A tapped mana source can still be sacrificed, and cannot pay a second tap. The return-a-permanent and discard-X costs use the same reservations. An announced X fixes the discard count. When the choice of cards defines X, the caster may choose any subset left after the required payments.

The payment receipt records each object-selection part and the selected objects' references and pre-move characteristics (CR 118.11, 608.2h). The casting and activation pipelines attach the receipt's object records to the spell or ability after the full payment. Stack copies carry those records. Effects that request a payment during resolution can read the same records from the receipt.

`QuantityDef.SacrificedPower` reads that entry's saved power for Greater Good. The ordered draw and discard are separate instructions (CR 608.2c). A nonpositive power draws no cards (CR 107.1b), and the controller still discards three or their entire hand if it has fewer cards (CR 609.3).

Where a spell may be cast from is judged at 601.2a by `Game/Casting/CastFrom.cs` and nowhere else (CR 601.3, #5142): the caster's own hand, or else a permission (`PlayPermissions.Casts`) or the card's own flashback or escape, at the price it names. An alternative cost is a price, not a permission, so do not rely on its `CanCastFor` for the zone. A new way to cast from outside the hand is added to `PlayPermissions`, which the offer and the judge both read. A permission that names no price casts the card as from the hand, faces included (an adventure, a split card's half, a modal double-faced card's back spell face; #5284); its characteristic filter is judged against the face being cast (CR 601.3e: `CastFaces.AnyFaceMeets` for the offer, only the face read as cast for `CastFrom` and `CastCosts`, `PlayPermissions.Casts(..., asCast: true)`), and fuse stays with the hand (CR 702.102a). A cast an effect makes while it resolves (CR 608.2g) is the same cast, by the same dispatcher and stages (#5211): the effect says so with an `EffectCast` (never inferred from how it is paid), which waives the card's timing and `CastFrom`'s permission, and may say "without paying its mana cost" (CR 118.9a: no other alternative cost; the choice of face and the additional costs stay). Effects call `GameContext.CastWhileResolving` after `WhyNotCastWhileResolving` ("copy it, you may cast the copy", CR 707.12, is `Primitives/CardCopies`; `CastPermissionGuardTests` fails on a new maker of an `EffectCast`). `Game/Casting/ResolvingCasts` asks the player which way, from the list the priority offer reads (`Game/Offering/CastOptions`): add a way to cast there, once, and both have it. A cost reduction of coloured mana is `CostReductionAbility.Color` (CR 118.7).

`EffectDef.CastFromHandForFree` offers the controller one cast from their current hand during resolution (CR 608.2g). When it follows a draw instruction, the offer includes the drawn cards and stays private to that player. The cast pipeline checks the proposed spell face or the combined mana value of a fused spell (CR 202.3, 601.3e, 702.102). It still requires any additional costs and cost increases.

`EffectDef.MayPutFromHand` is the one typed node for "you may put a (kind of card) from your hand onto the battlefield" while an ability resolves. The kind is a `CostSpellFilter` read from the card in the hand (`PermanentCard` for "a permanent card"), and the optional mana value bound is a `QuantityDef` read once as the instruction begins; a bound of 0 offers cards of mana value 0, lands included (CR 202.3). The card is put, not cast or played. A line that says more about the entry (how it enters, what it was put with, how many) adds a field to this node, never a second node. `MaximumCount` ("... for each") asks for any number up to the count, read once, in one `ChooseSome` pick from the hand, and puts them all onto the battlefield at the same time; it offers no card whose entry is prohibited, asks nothing for a count of 0 or an empty pool, and combines with neither `StampsEntry` nor `EntersTappedAndAttacking`. Both bots answer it with `HandEntryPolicy`: the highest mana values first, as many as allowed. `StampsEntry` records the ability (its source object and copy effect) on the entry's `CardMovedEvent`, for "... if it wasn't put onto the battlefield with this ability" (`TriggerDef.ObjectEnters.NotPutWithThisAbility`): the fact belongs to the one entry and is on no card. `EntersTappedAndAttacking` puts the card through `EntersAttacking.PutAsync` (CR 508.4): its controller chooses what it attacks, it was never declared, and with no combat it enters tapped only. A condition that asks the attack declaration (`ConditionDef.AsksTheAttack`, pack tactics) is read on an attack trigger only.

**Harmonize** (CR 702.180, #6835 follow-on): a graveyard alternative cost (`HarmonizeAlternativeCost`) with one optional creature tap (`HarmonizeTapCost`, `IReducesTotalCost`) that reduces generic mana by the creature's power, read as the cost is determined. `Game/Casting/HarmonizeChoice` asks for the creature at 601.2b and offers only creatures that leave the cost payable; the tapped creature is withheld from the mana search. The X asked after it reads the costs announced so far (`CastInProgress.Additional`), in the X prompt and in both bots. The card is exiled on every exit from the stack (`ExileWhenLeavesStack`), so an effect that takes a spell off the stack does so through `SpellStackExit` (`Return` for a bounce).

A permission is not an alternative cost, though the engine carries some as one, so a way of casting says whether it charges the card's own mana cost: `IAlternativeCost.ChargesItsManaCost`, read from the grant on the card. A card with no mana cost can't be cast a way that does (CR 118.6), and can be cast for an alternative cost, "without paying its mana cost" included (CR 118.6a). `Costs/UnpayableCost` is the one judge, asked at 601.2a, so the offer and the cast agree. A permission to play a card from exile, or a flashback given to one in a graveyard, names which it is with `PermittedCastPrice` (`ExilePlayPermission.Grant`, `Card.GrantRuntimeExileCast`, `Card.GrantRuntimeFlashback`); a graveyard-cast or escape grant takes no price and is the card's mana cost (`Card.GrantRuntimeGraveyardCast`, `GrantRuntimeGraveyardNonOwnerCast`, `GrantRuntimeEscape`). No grant takes a number read off the card: a missing mana cost reads as zero. A card given a flashback at its mana cost and a free one has both, and its caster chooses which (CR 702.34, 601.2b). The madness window, a price of its own, is `Card.GrantMadnessCast` (CR 702.35b).

A flashback or escape an effect gives a card keeps no price: the card holds the grant (`RuntimeFlashbackChargesItsManaCost`, `RuntimeFreeFlashback`, `RuntimeEscapeExileCount`) and its cost is read from the spell being cast, a split half, an Adventure or a back face included (CR 709.3, 712.8, 715.3a). `CastOptions.Granted` is the one list of those casts, read by the offer and by the bot's probes; a face's cost (`SplitCardCastCost`, `AdventureAlternativeCost`, `RoomDoorCastCost`) carries the ability as its `PermissionCost`, so anything that asks what kind of cost a cast pays reads `PermissionCost`. A flashback casts only an instant or sorcery spell (CR 702.34a) and fuse stays with the hand. A new granted graveyard keyword keeps its fact on the card and is priced there.

"You may play that card" from exile (#5890) is one grant, `ExilePlayPermission.Grant` (`GrantUntil` with its duration): a spell is cast for the price it names, a land is played as any land is, in a main phase of its player's own turn with the stack empty and with the turn's land drop (CR 116.2a, 305.1, 305.2); the offer to a client and to a bot is `PlayPermissions.Lands`. A "you may cast" line is the cast half alone. The permission belongs to the player it was given to, whoever controls its source after (CR 109.5, 113.7a), and to the exiled object, so it ends when the card leaves exile (CR 400.7). Its duration is a value of `ExilePlayExpiry`, kept by `ScheduleRevocation` alone and carried into a copy of the game with the other registrations: `EndOfTurn` ("this turn", "until end of turn"; CR 514.2), `EndOfYourNextTurn` (CR 514.2), `UntilYourNextEndStep` (the first End step of the player's that begins after the grant; CR 513.1). A card never counts steps for it, and ends it only by the action `Grant` returned, which takes both halves from that object and player alone. `ExilePlayGrantGuardTests` fails a file that grants the cast half alone for a printed "play" line.

"At the beginning of your next end step, ... for each of those cards that are still exiled" is a follow-up of the same effect, `ExileTopForPlay.StillExiled` (`StillExiledDef`, one leaf now: damage to each opponent per card). After the move it registers one delayed ability, `TriggerProgram.YourNextEndStepStillExiledProgram`, that names the exact objects in exile (CR 603.7c, 400.7), fires only at a step of its own controller (`DelayedObjectProgram.ControllersStepOnly`; CR 603.7e) and counts `About.StillThere` in exile as it resolves (CR 608.2h). A copy of the game maps the objects with the ability. A new act on those cards is a new leaf, not a second tracker.

`EffectDef.ExileTopForPlay` applies that permission to the cards it exiles from the resolving ability's controller's library. Its `Expiry` defaults to this turn. For `EndOfYourNextTurn`, the permission ends in the cleanup of the controller's first turn that begins after the grant (CR 109.5, 514.2).

`ExileTopForPlayFamily` reads the one- and two-card wording for each of those durations. The `upkeep-exile-play` proof covers the unconditional upkeep trigger that exiles one card and allows its controller to play it that turn, as printed on Count on Luck.

Which costs a cast may be announced with is judged at 601.2b by `Game/Casting/CastCosts.cs` and nowhere else (CR 118.8, 118.9, #5147): the alternative cost is one the card has or a permission names, at that price; a proposed additional cost is an optional one the card has; and a cost the way of casting requires (a flashback's sacrifice) is added there, never by the offer. A cost kind it does not name is refused, so a new way to pay is added there, read from the card or the game and never from the proposed cost object.

Primeval Bounty uses the caster and committed spell characteristics for its creature and noncreature cast triggers (CR 601.2i, 603.3a). The resulting ability resolves ahead of the triggering spell and can still resolve if that spell is countered. Its counter trigger chooses a controlled creature as it goes on the stack and rechecks that target at resolution (CR 603.3d, 608.2b). The separate landfall trigger gains 3 life for each land that enters under that controller's control (CR 603.2c, 603.6a).

**Behold (CR 701.4, 701.20).** An ordinary single-object behold uses the same eligibility and commit rules as a printed cast cost and in `Behold.MayAsync` during resolution. The payer chooses a qualifying permanent they control or a qualifying card in hand. The result records its object incarnation, origin and qualification at payment. A hand choice uses the existing reveal event and stays visible for the relevant resolving instruction or through the cast's stack entry. An object that leaves its zone cannot satisfy the old choice or inherit its reveal.

### Adventures and Omens (CR 715, 720)

A card carries its inset as `Card.AdventureSpec`, cast through `AdventureAlternativeCost`. A card built from a
definition of the Adventure layout gets the spec from its second face (`AdventureSpec.Of`) when that face has a
`SpellDef`; the spell program, copies and forks rebind the face. `InsetKind` decides what resolution does: an
Adventure is exiled and its caster may play it from there (a land front is played, CR 305.9); an Omen is shuffled
into its owner's library. A countered or fizzled inset goes to the graveyard, and a copy moves no card. A land
with an inset is cast as that inset from the hand, or from the top of a library when a permission covers the
spell (CR 715.3), and only played as itself.

A spell's own timing is judged by `Rules/TimingRules` alone (CR 117.1a), for the card read as the face cast
(`Card.ReadAsFace`, or the face on the spell): its types, the permissions that cover that spell, and Flash. A face
other than the front has its own Flash only (`SpellFace.HasFlash`), never the front's (CR 709.3a, 715.3b). No
alternative cost judges timing. A modal double-faced card's back spell face is built by a factory and declares no
flash of its own.

### Spell programs in simulations

A cast-trigger frame whose effect reads the cast spell's power keeps that spell's card incarnation and original caster. The effect reads the power of the selected spell face while it stays on the stack. When the spell leaves, its stack snapshot keeps that moment's power. Simultaneous moves capture it before any of their members move (CR 400.7, 608.2c, 608.2h). A fork needs the exact cast occurrence while its card still reads as a spell on the stack. After the card changes zones, it needs the fork’s own snapshot of that incarnation.

When a spell becomes cast (CR 601.2i), its occurrence records the selected
face or fused program, ordered modes and paid choices. The spell holds X,
target incarnations and division, paid last-known information, the gift
recipient and its stack exit flags. Forks share the immutable program, keep
the original entry IDs and map the operands. Each fork binds the program
with its own stack, players and services. Complete templates from the same
immutable pool without additional payments bind on the first target request
or at resolution, when the resolver rechecks the held targets (CR 608.2b).

For a permanent with Gift, the caster may promise the gift to an opponent as
an additional cost. When the spell or a copy of it becomes a permanent, the
recipient is attached to that incarnation. The Gift and any printed
gift-dependent enters ability trigger separately. An intervening condition
and delivery can still read the original entry if the permanent has left.
The chosen recipient who leaves the game receives nothing (CR 400.7d,
603.4, 702.174, 707.10, 800.4a).

A rules copy uses the same program for a new occurrence under the copying
effect's controller. The copy retains its appearance and paid choices. Any
new target changes only its selected slot, and retained targets keep their
original incarnations (CR 400.7, 707.10). A resolving permanent copy enters
as a token, including an Aura attached to its legal target (CR 111.12, 608.3).
The original spell alone moves its card on leaving the stack. Unavailable
programs or operands appear in the stack copy report. Live splice and buyback
casting and their fork coverage are tracked in #4868 and #4859.

A kicked permanent spell, including a stack copy, gives the permanent it becomes its paid kicker stamp. A linked enters trigger checks that incarnation at the event and can read its last known stamp at resolution after it leaves. Later entries have their own cast history (CR 400.7d, 603.4, 608.2h, 702.33e, 707.10).

An Offspring trigger checks the paid choice for its own printed instance at
entry and again at resolution (CR 603.4, 607.2i, 702.175). It can read that
incarnation's last known payment and copy its last known copiable values
after the source leaves (CR 608.2h). A spell copy becomes a token with its
copied paid choice (CR 111.12, 400.7d, 707.10). Tokens created by the
Offspring trigger and permanents that leave and return start with their own
cast history. Each fixed printed Offspring cost is attached with its
trigger. Priority and resolving casts offer the linked costs alongside
the underlying way to cast, including a cast without paying its mana cost
(CR 118.9d, 601.2b). The caster picks a way before payment. Announcement
checks the exact source, instance and cost, and each instance can be paid
once. The optional mana joins the spell's total and uses the normal cost
adjustments and rollback. The cast option ID retains the underlying way and
the selected instances through replay, even when the totals are equal.
Strict admission still requires a complete card record.

A standalone printed Offspring line in a generated creature definition uses
one frame for the full mana marker, the cast choice and its linked trigger
(CR 702.175). A permanent copying the definition gets the trigger bound to
the copied name for the life of the copy effect (CR 707.2). Its physical
card keeps its own casting costs.

A printed “This spell can't be countered” paragraph is a static ability of
the selected spell face (CR 113.6g, 701.6a). Cast-time spell templates account
for the resolution instructions separately. A rules copy retains the
printed protection (CR 707.10). A grant consumed by the next successful cast
or paid for during casting applies only to the original spell.

A typed modal spell whose largest number of modes depends on the game ("If you control a
commander as you cast this spell, you may choose both instead") holds a `ModeLimit`: a condition
and the most that can be chosen while it does not hold. `AnnounceChoices` judges it once, for the
caster, as the modes are announced (CR 601.2b, 700.2); `SpellDefinition.MaxModes` stays the printed
maximum. A spell being cast is no permanent, so the condition is asked with
`ConditionDef.HoldsFor(player, spell)`. A kind of condition that asks only about players and what
they control says so with `AsksOnlyPlayers`; any other is refused when the definition is built.
A generated definition writes a limited modal whole (each mode through `EffectDef.Modal.CreateMode`,
which derives the prompt from the typed targets and effect, then the `ModeLimit`) or not at all,
never without its limit.

At resolution, `ChosenModes.InPrintedOrder` selects the announced modes that count
and returns them in printed order (CR 608.2c, 700.2d). The spell program retains the
announced mode indices, and each occurrence keeps the corresponding target positions
(CR 700.2c, 700.2g).

A grouped combat firing carries its damaged opponent into each mode that refers to
that player. Targeting checks that player's current control at announcement and
resolution (CR 603.3d, 608.2b). Damage to each other opponent excludes the captured
player from the controller's live opponents and sends the remaining hits through
one simultaneous damage event (CR 102.2, 120.4, 800.4a).

The spell template composer resolves whole instructions in printed order (CR 608.2c).
Alongside a fixed draw it reads a standalone Proliferate instruction through the Proliferate
family and uses the shared action (CR 701.34a). A fixed draw can also appear alongside a
multiword typecycling paragraph. The printed keyword reader must recognize that full
paragraph and the hand-ability binder must be able to build it (CR 702.29e).

### Announced X

The cast or activation proposal owns the announced number until it puts its object on the stack (CR 107.3, 601.2b, 602.2b). Target selection uses the proposal. A target recheck, mana value on the stack, resolution, and copies read the stack object's choice (CR 202.3e, 608.2b, 707.10). Rules that read an unannounced X use zero. Activation offers with a mana-value-X target test the candidate mana values through the payment planner. The resolving permanent spell passes X through its battlefield entry, including when a copy resolves as a token. Entry replacements and ensuing triggers capture that entry's X (CR 107.3m).

A proposed commander spell contributes its current spell mana value during payment (CR 601.2a–b, 202.3e, 903.3e). The cast proposal supplies the designated object and announced X while its physical zone move is pending. A reversed cast restores the card's contribution from its original zone (CR 732.1).

A cast trigger's "if mana from a Treasure was spent to cast it" is `ConditionDef.TreasureManaSpentOnTriggeringSpell`, and "that spell's mana value" is `QuantityDef.TriggeringSpellManaValue`. The firing fixes whether the spell's `ManaSpent` holds a Treasure unit as it triggers and reads the same answer as it resolves (CR 601.2h, 603.4); the value is the announced mana value below, never the mana paid (CR 608.2h). Both are shared definitions: Alchemist's Talent's level 3 uses them, and a later reader of the same words (Mastermind Plum and Smaug share the condition) uses them too.

"Treasures you control have "{T}, Sacrifice this artifact: Add two mana of any one color."" (Alchemist's Talent's level 2, Goldspan Dragon) is `StaticTapManaGrant.TwoOfAnyColorForTreasures`: a grant of a `TapManaDef` with `SacrificeSelf` (CR 605.1a, 611.3a, 613.1f). Each Treasure its controller controls has that ability beside its printed one, so the two never multiply, and two grantors give two abilities. A static ability in a section of a Class may register a continuous effect only when the effect depends on the section's marker (`WhileOnBattlefield`, `inASection`), which is what closes it below the level (CR 716.2a).

Typed spell-cast triggers keep the announced mana value from `SpellCastEvent` in each firing (CR 202.3, 601.2i, 603.2). The value includes the announced face and each X. It survives the spell leaving the stack, later casts of the same card, and simulation copies. The cast-specific read distinguishes a zero mana value from a firing for another event. A controller cast trigger can listen from any legal origin, or use `SpellCastFromHand` when its frame requires a hand cast. The `cast-mana-value-bounce` trigger partition pairs that unfiltered cast with an optional opposing nonland permanent target capped at the value, returned to its owner's hand (CR 400.3, 608.2b).

A target bounded by that value compares the permanent's current mana value with the firing's captured value (CR 202.3, 603.3d, 608.2b). Mode availability, the target prompt, retargeting and resolution make the same comparison. A permanent that changes type, control or mana value is checked again against the announced requirement.

An "as though it had flash" permission is checked for the actual caster and the proposed spell's characteristics (CR 109.5, 601.2a, 601.3, 609.4, 702.8a). `TimingRules` consults the game's flash grant registry. A typed battlefield permission follows its source's effective ability and current controller (CR 611.3a, 613.1f). A cast still requires its own zone permission, payment and priority.

A static ability that gives a keyword to the spells its controller casts (`StaticSpellKeywordGrantDef`, Wildsear's "Enchantment spells you cast from your hand have cascade.") is read once, when the spell becomes cast and its costs are paid (CR 601.2i, 604.1, 109.5, 702.85a, 702.85c). `CastKeywordGrants` reads the current abilities of battlefield permanents the caster controls, so a source that lost its abilities or left during payment gives nothing and one that leaves afterwards does not undo it (CR 113.7a). Each instance is the keyword's own trigger (`CascadeHelper`), with the spell as source and the caster as controller, and it carries the spell's mana value as cast (CR 202.3e, X included). Only a spell cast from the named zone is given it: not a copy (CR 707.10) nor the free cast a cascade makes from exile. The trigger is a `TriggerProgram.KeywordProgram`, so a copy of the game rebuilds it like storm. A grant may name no zone (`SpellOrigin.Any`, `CostSpellFilter.Any`) and only the caster's first such cast of a turn that spent mana from a Treasure (`SpellGrantOrdinal.FirstPaidWithTreasureManaEachTurn`, Rain of Riches). `TurnState` records on every cast whether mana from a Treasure was spent (`HasCastWithTreasureMana`), with or without a source in play, so a spell cast before the source arrived or countered still counts and a copy, which is not cast, does not.

### Changing targets

A cast or activation matches targeting triggers at target choice, before payment (CR 601.2c, 602.2b, 603.2e). The proposal retains each match with the source, controller and values it read at that point. Once the action commits, the targeting event names the exact stack entry and releases those firings to the ordinary APNAP order (CR 603.3a–b). A reversed proposal discards its provisional matches and uses no trigger allowance (CR 732.1). Rules copies, triggered abilities and target changes to existing entries match and publish together.

`TargetChange` checks one proposal against the whole announced set (CR 115.7,
707.10c). Every position keeps its held object or takes a replacement. The
announced counts and any damage assigned to each position carry over. A card
that returns after a zone change is a new object (CR 400.7).

Copy prompts use the existing target command for each position. An empty answer
keeps that position when the remaining choices can still form a legal set.
Otherwise the prompt offers an empty answer to keep the entire original set.
Distinct target positions use bipartite matching. One alternating-path search
finds all replacements that leave the remaining positions assignable. Separate
target words can reuse an object unless the spell requires different objects.
For relations between choices, such as a creature controlled by a chosen player,
the final proposal must satisfy the relation or the original set is kept.
A copy announces its targets when it enters the stack. An existing stack
object announces only objects that became targets of it.

**Becomes the target (CR 115.7, 603.2c, 603.3a, #6305).** The typed trigger
checks each distinct announced permanent against its live characteristics and
controller. An opposing spell or ability can produce one firing for each
matching permanent. Each firing remembers that opponent for the untargeted
damage, with the ability's source dealing it through the damage funnel
(CR 113.7a, 120, 608.2h). Ward still uses the entry that chose the targets.

### Copying a spell

An effect that copies a spell calls `SpellCopier.PushCopyAsync`. The default policy lets the copy's controller choose new targets from the live pool. An effect that just copies a spell specifies `SpellCopyTargetPolicy.Keep` and retains the original target slots and object incarnations without prompting (CR 400.7, 707.10, 707.10c). Both policies build a distinct spell through the same copier and put it on the stack through `OntoTheStack.PutSpellCopy`. A retained target must still be legal at resolution (CR 608.2b).

`SpellCastOfChosenCreatureType` links to the creature type chosen as its source entered. It checks the source's controller and the announced spell's current subtype at the cast event (CR 601.2i, 603.2, 607.2d, 614.12). A kindred spell can qualify, and changeling contributes creature types on the stack (CR 308.2, 702.73a). With `CopyTriggeringSpell`, a match retains that exact stack occurrence for the firing, including its last-known face if the card leaves and is cast again. The same typed firing and spell programs restore that occurrence in a fork. The copy keeps the cast's targets and belongs to the firing's controller (CR 603.3a, 608.2h, 707.10).

An enchantment entering as a copy makes its own creature-type choice for its copied trigger. A permanent that becomes a copy while already on the battlefield skips the entry choice. To qualify a later cast, the trigger requires a choice recorded for its installed copy effect (CR 607.5, 614.12, 707.2).

## Activating an ability (CR 602.2, 606; #4605)

`ActivationPermission` checks that the source still has the activated or loyalty ability, that the ability works from its current zone, and that the player may activate it (CR 113.6, 602.2, 606.3). The controller activates abilities of permanents and objects on the stack, with the owner as the fallback when there is no controller. In other zones the owner activates. The priority offer and dispatch use the same permission check. The activation establishes permission during the announcement, before costs are determined and paid (CR 601.2e, 601.5, 602.2b). If control changes or the source leaves while the player pays, the locked costs still need to be payable.

A mana ability asks the same rule (CR 605.3a, 113.6, 602.2): `ActivationPermission.WhyNot(IManaAbility, Player)` through `ManaAbilityActivator.Allows`, which adds the ability's own gates (`CanActivate`). The source has the ability when it is attached to the card and not lost; for an intrinsic ability marked with `ManaAbility.GivenBy`, `EffectiveManaAbilities.Gives` checks the current land type and ability loss whether a printed frame attached it or a layer effect supplied it (CR 305.6, 613.1d, 613.1f). It works from the battlefield unless it declares another zone (`ManaAbility.ActivatedFrom`: Simian Spirit Guide's hand). A `ManaPaymentPermission` belongs to one player and is in no zone, so only that player uses it. `TurnDriver.DispatchManaAbility` judges before it asks the player anything (the cost choice of a sacrifice cost, CR 701.21a) and returns false when it refuses, which `PriorityLoop` treats as any refused action: a bot passes, a person is asked again. Priority, payment and the battlefield snapshot read the ordered effective abilities through `Payment.AbilitiesOf` (CR 305.6–7, 613.1d/f). Priority asks `OfferDryRun` which can be activated immediately. Payment checks the same permission and can sequence a feeder before a mana filter (CR 601.2g–h). The pass-only shortcut uses the immediate query, and bot search omits standalone mana actions. When the submitted colour names several usable abilities, the facade asks the player to choose one before costs are paid. The choice names an ability on the offered incarnation of its source (CR 400.7). The dispatcher rechecks permission and payability before paying. Unspent mana empties as each step or phase ends (CR 106.4, 500.5).

A line whose set is read from the game (`OutputSetMana`: "could produce" and commander identity) also has one ability for an empty set, usable only then: the permanent taps, adds no mana and is not "tapped for mana" (CR 605.2, 106.5, 106.12a). It is offered and activated like any other (`ActivateManaAbilityCommand.Color` "" when it is the only usable one, else "0"), and `ManaAbility.TapsForNothing` keeps it out of every payment, `ManaAvailability` and the bot's mana pick.

At priority, a departure during an object cost withdraws the choice. The dispatcher checks the source and payer again before offering the cost from the current position. During mana production, `ManaAbilityActivator` settles returns and takes up pending departures at `DepartureBoundary.Mana` before depositing anything (CR 104.3a, 605.3b, 800.4a). Once the cost is paid, loss of the source alone does not stop production for a surviving player (CR 113.7a). An unpaid activation or a departed payer can leave the proposal short of mana, so the existing journal handles reversal (CR 732.1). Errors in replacements and replay propagate to the driver.

The priority offer and the activation pipeline pass the activating player to
the same condition check (CR 602.5b, 109.5). On the battlefield this player
is the source's current controller. In a graveyard the card has no
controller and its owner is the player who can activate it (CR 108.4, 602.2).

`Majik.Core/Game/Activating/ActivationPipeline.cs` is the one way an activated or loyalty ability is activated: stage 602.2a, then 601.2b to 601.2i (CR 602.2b), on the same pipeline, journal and payment stages as casting (`Majik.Core/Game/Proposals/`). `ActivationTotal` is the one pricing of an activation (#5148): a mana cost that depends on the target (`ManaCostCost.ReadsTargets`, an equip cost) is given the targets and never reads the ones an ability object holds; the offer asks whether some legal target makes it payable, and the target prompt lists those targets. The total is locked in at 601.2f, the cost choices and the payment are asked in 601.2g, and costs are paid only in 601.2h; a loyalty cost is one of them. A refusal reverses the journal and publishes `ActivationReversedEvent`, and `PriorityLoop` treats it as it treats a refused cast. An accepted action is dispatched in one place, `PriorityLoop` with the dispatchers `TurnDriver` gives it; the facade has none of its own. A mana ability is not proposed and does not use the stack (CR 605.3). `ActivationPipelineGuardTests` fails on a second path, and the build fails on a `Stack.Push` outside `OntoTheStack.Put`, which the two commit stages, the trigger drain and `SpellCopier` call (#4608, #5300).

The fixed-mana pump that grants trample to another target creature uses `TargetRules.NotItsSource` when choosing its creature (CR 115.1c, 602.2b). Any controller’s creature is eligible if it satisfies the ordinary targeting rules. The selected incarnation must still be legal at resolution (CR 400.7, 608.2b). Both continuous changes apply to that creature and end at cleanup (CR 611.2c, 613.1f, 613.4c, 514.2).

**"Abilities of <kind>" means abilities of permanents** (CR 109.2). Mana spent only on "abilities of artifacts" pays no cycling or other ability of a card in a hand or a graveyard; "abilities of artifact sources" pays it. `ManaSpendContext.ForAbilityCost` records `AbilitySourceIsPermanent` when it is built, so an ability whose cost sacrifices its source is still an ability of a permanent while its mana is paid (CR 601.2h, 602.2b). A hand-written `SpendRestriction` of the first wording reads it (Eldrazi Temple).

A text-built mana ability whose line has a cost beyond mana and {T} is read whole by `CostedManaLine` (`Majik.Core/CardData/`) and lowered to ordinary `ManaAbility` objects, one per choice; `OracleManaBinder` removes the line before its other patterns run. It reads "{T}, Pay {E}…: Add …" (CR 107.14) and "{T}, Pay N life: Add …" (CR 119.4, 119.8) with a plain list of outputs; a "Spend this mana only …" sentence is taken off first and restricts the mana (CR 106.6). Any other wording stays unbound and in the mana inventory (`Majik.Core/CardData/unresolved-mana-lines.tsv`), never bound in part (a printed condition or rider keeps its own binding, as Spire of Industry's and Boseiju's do). The ability pays the energy itself (`ManaAbilityCosts.PayEnergy`), life is paid by the one payment rule (`ManaAbilityCosts.PayLife`, `LifePayment.CanPay`), and nothing captures the source or a player, so a control change or a copy pays from its own controller (CR 602.2b, 707.2). A factory that owns such a line lowers it the same way (#4074).

Ferocious tap mana checks whether the activating player controls a creature with effective power at least four before paying the tap cost (CR 207.2c, 602.5b, 605.3a). `FerociousManaFamily` reads the complete paragraph into a `TapManaDef` with an activation condition. The definition and text binder use the same condition for the chosen bearer and controller. Ordered payments evaluate it with the taps, counter changes and departures that have already occurred. If the available activations only tap sources and move mana, the search can decide independent starts first when no characteristic writer reads either change.

The payment search also checks which facts a departing object can change. Devotion reads its controller and the relevant symbols in its mana cost (CR 700.5). A continuous effect's direct writes apply to its possible recipients, including when another layer could change which objects match the selector (CR 611.3a, 613.6). A static ability that the effect grants can still write on other objects. When a dependency remains possible, the search keeps the affected activations in order.

`LandCountManaFamily` binds a fixed tap-mana line that requires a minimum number of lands (CR 109.5, 602.5b,
605.3a). `TapManaDef` carries the exact count into `ManaRead.Controls`, which counts the controller's current land
objects through the type layer. The source counts while it is a land, and tapped lands count until they leave.

`EffectDef.LookAndTakeToHand` looks at the top cards of the controller's library, lets them reveal one card that a `CostSpellFilter` describes and take it to hand, and bottoms the rest in a random order (CR 401.4, 608.2c, 701.20). It is not a draw, a shorter library gives what it has, and only a card that is still the object looked at moves (CR 121.1, 400.7). `CardText/LookAndTakePhrase` reads the effect apart from any frame. `LookAndTakeActivationFamily` plugs it into an activated line whose costs are mana without X, {T} and sacrificing the source; the text binder binds the same frame, so a card with a second unread line still has this ability. Triggered and spell lines, and "in any order", do not read it yet.

Declare a mana ability's mana price with `ManaAbilityCosts.PayMana` or as the mana part of a combined cost. `ManaAbility` checks and pays that price from the current controller's pool, accounting for spending restrictions (CR 109.5, 106.4, 106.6, 602.2, 605.3). The payment search checks the same declaration against the projected pool. The source can change controllers while mana stays in the pool of the player who received it. A callback receives the activating player, including when paying the cost moves the source to another zone. Declare an object cost with `ManaAbilityCosts.Pays`. `ManaAbility.CanActivate` checks that same component for the current controller, including when the source changes control (CR 602.2, 605.3a, 601.2h).

A tap mana ability with `TapManaDef.DoubleOutputIf` keeps one choice per printed color. The amount is read after paying the tap, against the activating player's effective battlefield (CR 605.3b, 608.2h). The payment search projects the same read after each candidate activation. It follows layer dependencies to group independent taps and preserves the order of costs that can change the answer. If the amount is unknown, a plan can spend units guaranteed by both resolutions with compatible replacement and trigger choices. Live activation deposits the full output. Any surplus stays with its originating source in the activating player's pool (CR 106.3, 106.6).

A fixed restriction to casting a creature spell of a named creature type uses the same `CostSpellFilter` in `TapManaDef.SpendOnly.Spells` and the Oracle mana binder. `SpendOnlyDef.AbilitiesOf` adds "or activate abilities of" such permanents (CR 109.2), as in "cast Dragon spells or activate abilities of Dragons"; restrictions built from equal data are equal, so the mana of two such sources groups in the payment search. The abilities' source is read as it is when the mana is spent, or as it last existed if it left after the activation began (CR 608.2h). Both card type and subtype are checked on the proposed spell. Each mana unit keeps the restriction through replacement, departure of its source and game copies (CR 106.4, 106.6, 601.2a, 702.73a).

CR 106.12 and 605.1b distinguish a permanent tapped for mana using its own tap symbol from mana entering a pool. The trigger manager snapshots the triggered mana abilities that match the event. The mana engine resolves their choices and effects during the activation or deposit (CR 605.4a). A tap trigger reads the originating ability's production after replacements. Each added unit retains the trigger's source, duration and spending restriction. The payment search projects the same alternatives and validates the units it spends. A reversed activation takes back its bonus units, reversible damage and pending triggers together (CR 732.1).

A resolving mana instruction evaluates its quantity once. Mana Geyser counts tapped permanents with the effective land type that the spell controller's opponents control. `EffectDef.AddMana` deposits the amount through the resolving mana path. An ordinary cast records its card on the stack. A cardless spell copy records its own spell ID, and its controller and copied snow characteristic govern production. The pool, spending receipt and payment replay retain that identity (CR 106.3, 106.4, 107.4h, 112.1a, 608.2h, 707.10).

Tapped-for-mana abilities fire once on the originating tap. Mana-added abilities match the final addition against the source’s land type, the recipient and the chosen color. The replacement bus supplies the possible orders (CR 616.1). An addition that repeats on its causal path draws the game only if its mandatory firings have no finite completion (CR 104.4b, 731.4). To price a cost, the planner combines terminating outcomes of every sibling firing until it finds no new bounded mana totals. The payment witness keeps the actual units and choices, including replacement orders. A player may repeat an escapable addition and choose a different order to stop. An active unspent-mana reader keeps a repeated player choice open. A deterministic recurrence with a live reader observes real deposits against a bound taken from starting pool, board and effect values, including power and toughness. A non-pool board change restarts the count. The bound includes 1,000 extra cycles for constants in opaque effects. With a reader active the planner may omit a chain. A player can activate it manually and pay from the resulting pool. An unplanned bot takes a shortest known exit or concedes its seat once its choice repeats without a known exit.

Payment commands echo the option number from the prompt. A distinct number identifies each selectable triggered-mana output so the plan and replay keep the player's choice even when the payment spends only base mana. Priority and bot X estimates count the largest total of each independent firing. Independent copies with the same bonus choices share one payment option per color distribution. Each option retains its concrete source units and trigger choices. Offers, auto-pay and the manual source list use the same payment search. A filter activation spends specific floating units before producing its output. Another filter may spend those units. Plans that omit the activation inputs are reconstructed against their ordered activations and final unit assignments. When no activation costs mana, the search can match the remaining typed and generic pips directly. The budget limits the number of visited states retained for reuse. A full cache still searches the remaining choices.

Bot payment records keep the units spent on each mana activation as well as the final assignment (CR 106.4, 605.3a). Each input names its position in the pool immediately before that activation, where a unit may already have been floating or just produced by an earlier activation. Replay rebinds those positions to the current projected pool and uses the normal payment checks. Earlier records without activation inputs still infer those choices from their final assignments.

A static grant of a fixed tap-mana ability belongs to each creature in its current group. Rishkar reads creatures its controller controls with any counter (CR 109.5, 122.1, 611.3a, 613.1f). The compact payment search checks the exact grant and tap eligibility after each earlier activation and searches in order if its proposed sequence fails (CR 302.6, 605.3a). `PaymentCharacteristicStability` follows the grant's characteristic dependencies through the layers. When tapping and moving mana preserve the grant and its tap eligibility, the ordered search can decide those taps together with ordinary sources and use their mana to fund priced activations. Counter changes and departures stay in activation order. A summoning-sick creature must have known haste to pay a tap cost. Mana already added to the pool remains when a later activation removes the grant (CR 106.4).

An unrestricted fixed-mana self pump uses the same activation pipeline each time its controller has priority
(CR 602.2). The resolving instruction applies to the exact battlefield object referenced by the activation
(CR 400.7, 611.2c). Its fixed power and toughness modifiers apply in layer 7c and end at cleanup (CR 613.4c, 514.2).

An intrinsic printed color protection line builds one typed protection ability per color, in printed order (CR 702.16g). A leading flying or first strike keeps its own combat marker. Targeting, attachment legality, blocking and damage prevention use the same current protection and source-quality checks (CR 702.16b–f).

### Damage sweeps by flying status

`ActivatedFlyingSweepFamily` reads fixed mana activations that have their creature deal a printed amount to each creature with or without flying. The typed effect checks effective creature type and flying at resolution. A printed “other” excludes the activating source's incarnation. The qualifying creatures receive damage in one batch under CR 120.4 and 608.2c.

### Boast and speed

Boast (CR 702.142) uses the activated ability's keyword identity. The source object's attack history and its own uses of that ability are checked by the normal activation stages. An effect like Birgi's alters the number of uses. The activation announcement identifies a boast for triggered abilities that ask.

Start your engines! starts a player at speed 1 during state-based actions (CR 704.5z). The player keeps their own speed and advances through a triggered ability when an opponent loses life on their turn (CR 702.179). Max speed is a copiable static ability that grants its child in layer 6 while the current controller has speed 4 (CR 613.1f, 702.178 and 707.2). The same self-grant supplies ability and keyword queries. It functions on the battlefield by default and in the zone the granted ability specifies, such as the graveyard for a Surveyor. A card outside the battlefield or stack reads its owner's speed (CR 109.5).

## Paying mana (CR 601.2g–h, 605.3a)

`ManaPaymentResolver` uses the same ordered activation plan for an offer, a payment proposal, a named-source answer and the bot. An occurrence records the chosen ability, mana spent on it, any objects it takes, and the mana it produces. `ManaPaymentState` projects those costs against the resources still available and reserves what the spell itself needs. A tap cost and a sacrifice can use one creature in that order. A second tap or a second sacrifice cannot reuse it. The compact suffix search applies to independent one-use sources. Repeatable and competing sources use the remaining resources and spend restrictions to prune the search.

Which search answers (`Costs/ManaPaymentCostedSources.cs`, #5798). The compact search handles free sources and the order-free ones: a `{T}` ability used once that costs only life, damage to its controller or energy (`ManaPaymentState.IsOrderFree`). Their order changes no verdict, so it takes each only within the life and energy the payer can spend, prefers the fewest sources, then the least life and damage, then the least energy, and lists the life paid before the damage dealt (CR 119.4, 120.3). The ordered search handles every other reason (`OrderedReason`: a mana price, a cost component such as tapping another permanent, counters, sacrifice or discard choices, opaque, repeatable or state-reading abilities; a repeated source, tap choices). It decides the plain and order-free sources first (`Costs/ManaPaymentPlainPhase.cs`, #5808, #5862): a `{T}` ability whose only cost beyond the tap is life, damage or energy, with a fixed output of unrestricted mana and no other role in the payment, and a tap-only ability with an opaque condition or output, which is activated before anything is paid (`ManaPaymentState.ReadsTheBoardFirst`, #5903). A mana ability that costs more than its tap declares what it reads (`ManaRead`; guard `ManaAbilityCostsGuardTests`). Mana abilities may be activated in any order before costs are paid (CR 601.2g). When these taps cannot change a later characteristic read, they go to the front of the plan: opaque reads first, then life payments, then damage (CR 119.4, 120.3). That pass keeps one state per distinct result (the coloured symbols still unpaid, the spare mana a price can name, a count of other spare mana) and per price worth telling apart (sources, life paid, life and damage, energy), and the ordered search runs once from each result no other result beats. A life payment with no mana price, no other cost and a fixed output (`PaysLifeAhead`: Spire of Industry, Channel) has nothing that must come before it, so the ordered search does not count the decided sources' damage against it and the plan makes it before them (#5903). A repeatable one is not activated once the pool holds as much of its mana as any payment could use. A source that costs life, damage or energy stays in the ordered search where the order can matter (`DecidedFirst`): beside an opaque ability that costs more than its tap; and, for damage, beside an ability that pays life and has a mana price when the life total does not cover every source and none is kept back (#5923). Among payments it finds, it takes the fewest sources, then the least life and damage, then the least energy, then the fewest sources that spend more than a tap (a mana price, a counter, a sacrifice). States no longer grow with the subsets of the plain or order-free sources; they still grow with the other sources, except that a life or energy budget that cannot fund a cost refuses it first. A question whose only priced sources are order-free never enters the ordered search and visits at most sources x (the cost's remainders) x (life + 1) x (energy + 1) states per search; auto-pay then asks with every priced source first and halves to the fewest, one search when nothing pays and about log2 of the priced sources when something does. With a filter or a source searched in order it adds priced sources cheapest first, as before. Sources searched in order that nothing tells apart are searched as a group (#6467, `Costs/ManaPaymentSourceGroups.cs`): same name and number of required uses, the same abilities (price, life, damage, energy and each unit they make once mana triggers and replacements are applied), the same restricted mana able to pay an ability of theirs (CR 106.6), and none that another cost chooses, taps, takes or names; only abilities that tap their source, cost what the payer has and make a fixed, declared output. One untapped member is tried per state, so a state holds how many of a group are tapped, and the payment found is the one a search over each source finds. When a source has a mana price, the state also counts together unrestricted mana of a type that neither the cost nor a price names (CR 107.4b), mana that differs only in the source that made it is one way to pay a price (both except in a manual payment whose floating mana may cover the generic part), and a cost above what every source makes over its price is refused without a search. When the search ranks plans and the same source can tap for free or as part of a cost, it keeps the spare colours apart. This preserves the first visit to each distinct pool and the choice of activation. A yes/no question (an offer's affordability check, `ManaAvailability.CanPayWithAnySource`) stops at the first payment it finds and never ranks payments.

When auto-pay keeps the last life or the cost reserves life for later, the compact search counts fixed damage from independent mana triggers against that budget. Otherwise it puts independent life-paying taps first. When each of those taps causes the same amount of damage, the budget includes one extra hit because the final trigger resolves after its life payment. Every earlier hit must leave enough life for the next payment (CR 119.4, 605.4a). The ordered search handles unequal hits. Protection uses the damage source's effective qualities and respects effects that make damage unpreventable (CR 702.16e, 615.12).

A filter still needs an earlier source or floating mana to pay its price. Independent taps can supply that mana in the plain phase. When sources can each be used once and their output cannot grow, the gross output ignoring prices bounds what any ordering can pay, even if a replacement changes life during payment. Only a plan with actual funding units can authorize the activation (CR 601.2g, 605.3a).

**The prompt's list of payable sources** (`PaymentRequest.Options`, `ManaPaymentResolver.OptionsFor`; `Costs/ManaPaymentUsefulSources.cs`) names each source some accepted payment uses. Where a filter or an ordered source is on the board, a Phyrexian split the floating mana already pays needs no source (CR 107.4f). A source whose mana the cost lacks and that costs only its tap or its own sacrifice is listed once anything pays the split: added to a payment, it leaves the mana it replaces floating (CR 601.2g). On a fixed board (every ability shows all it makes, no condition another activation can turn on, costs only tap, own sacrifice, mana, life, damage or energy, each source used once) a proof rules a source out without a search: it follows the source's mana through the filters and lets the other filters take all the floating mana they could; equal sources share one answer (`Signature`); only the rest are searched, up to 2,000 states each, and only through the outputs the same proof leaves (a Treasure with one- and two-mana abilities is not searched for colors nothing needs). An ability whose condition is false and stays false is no way to pay (CR 602.5b). A source left undecided there is not listed; naming it is still judged in full. `ProblemWith` uses the same proof to refuse named sources. Other boards are searched for each source. A program's empty answer asks only for the reason (`WhyNoAutoPay`), never for the list.

Battlefield counts lose mana as the payment removes permanents. The opening output can rule out missing colors on those boards when mana bonuses also only shrink and no mana replacement can turn smaller production into a different color. Damping Sphere can cap two black mana at one colorless, then leave one black mana alone after a Swamp departs. The ordered search handles that case.

Damage replacements can declare necessary restrictions on sources and recipients. For example, a creature recipient excludes damage to a player, and a controller recipient excludes another player when control stays fixed. A creature-source restriction requires proof that every possible source stays a noncreature. When a replacement might apply, the ordered search tracks life and prevention after each activation (CR 613, 614.1, 615).

The transition evaluates each activation condition and output against the state left by earlier activations. It counts surviving permanents and remaining counters, and carries turn limits through the payment. A condition or amount available only as a live callback can run before a resource payment changes the board, hand, life or counters. The pool inventory guard lists these callbacks. A proposed order that loses a prerequisite is refused before the first activation.

Legacy power callbacks can declare the characteristics, zones and resources they read (CR 604.3, 613.4). The stability proof uses those inputs to group independent taps. A change to a declared input still matters, including life paid and cards leaving a counted zone. A typed effect's selection can exclude a departure when the fields needed to exclude it stay fixed. For example, a Treasure with no relevant mana symbols cannot change devotion (CR 700.5). The search reserves the mana guaranteed by a post-cost output when the projection cannot settle its exact amount. Live resolution deposits the actual mana in its original color and with its original source (CR 106.3, 605.3a–b).

Once the characteristic read proves control and type stable through the proposed activation costs, ordered payment checks which mana-added listeners can see the payer receive mana (CR 605.4a). A tap listener with declared inputs can take part in that chain while leaving equivalent taps eligible for grouping. Its output can depend on what the tap produced. A listener attached to a land outside the possible activations cannot see a tap in that payment. A reachable opaque callback, departure, redirect, rider, replacement or change to the active registrations can require the search to retain ordering. Ordered groups compare the exact producer of each bonus unit. The activated permanent supplies the origin for its own units when the plan chooses that source.

The stability proof follows the characteristics each effect reads and writes (CR 613). An anthem's power and toughness do not change a grant that reads creature type, control and counters. A change to an activated-ability grant does not register a mana trigger. For a proposed departure, the proof checks whether the departing object can satisfy a selector or contribute to a count such as devotion. It retains order when a relevant change remains possible.

A named source may appear more than once in a mana payment. An ability with a chosen sacrifice or discard asks separately for each occurrence before the first one is activated. Auto-pay still leaves those choices to the payer. A life-for-mana permission from a resolving spell lasts until cleanup, and each activation spends the life named on that permission.

A mana activation can enable a later one even when its own mana remains in the pool (CR 106.4, 601.2g–h, 605.3a). Tap choices and counter costs can change what a later activation reads. If a named activation contributes no mana to the payment, the planner checks whether the remaining choices can still pay with their recomputed outputs and conditions. A counter can be necessary when it increases a later output that was already legal.

At a multiplayer proposal or declaration, a departure retires the pending offer. The engine checks the unfinished choice against the current board and builds any replacement offer from the live mana sources and cost objects. The cost locked under CR 601.2f, 508.1h or 509.1d carries through that retry. Completed mana activations remain in the journal and their output is available to the rest of the payment. If the action cannot finish, the journal reverses the action under CR 732.1, including its exceptions for library operations. A surviving client receives the replacement through the existing payment prompt.

For a declared characteristic condition, ordered payment reads the same layer engine on the board left by its earlier activations (CR 605.3a, 611.3b, 613). The view starts with the battlefield and adds the information requested by typed layer reads. A public hand or library count supplies only the number of cards (CR 400.2). Departed objects stop granting static effects, and taps and counter changes enter the layer view. An object reserved for another cost stays in the view until it leaves. An opaque writer makes its possible writes uncertain on the objects it can affect. Selectors and quantities inherit uncertainty through the objects their own zone, control and attachment requirements can reach. A known creature that meets an existential condition supplies it even when another creature has an uncertain characteristic. A switch with fixed recipients exchanges each recipient’s power and toughness together with the certainty of both values (CR 613.4d).

A basic land ability checks its own subtype, the Land type and the payer's control (CR 305.6–7). When all early layer effects preserve those facts, it can use the live characteristics. Creature animations and subtype changes otherwise participate in the typed layer pass so other selectors can depend on them. An attachment names its actual recipient, and a resolving effect can retain its source and a different fixed recipient. The search can group ordinary taps beside an ordered counter cost when the counter changes occur outside the early effects’ inputs. A later subtype read still checks the remaining objects, so sacrificing its sole witness can change the legal order. A counter or tap that can enable a later source stays in the ordered search even when the mana it makes stays floating.

Both payment searches can use an opening condition or output once they prove its declared inputs stay fixed (CR 601.2g, 605.3a, 613). The proof follows effects through the layers and checks which departing objects can affect the read, including that a token cannot add a card to a graveyard count (CR 111.7). During plan validation, the same proof can establish that a characteristic the projected layer view could not compute still has its opening value. Class levels are fixed during mana payment because leveling up requires resolution (CR 716.3). The condition of a granted tap mana ability is proved when its granter cannot leave and nothing in the payment changes what the grant's filter reads: a Treasure that leaves takes only its own ability away (CR 611.3a).

An ordered search can count interchangeable self-sacrificing sources together when its remaining reads, costs and mana deposits cannot distinguish their identities. The payment still records the exact source, output choice and units spent on each activation. Costs that change life, taps, counters or relevant objects keep the order their reads require. For repeatable sources that consume declared sacrifice candidates, the opening candidates bound the number of activations that can fund the rest of a payment.

When a remaining read can change as tokens leave, the search still counts self-sacrificing tokens that are equal in everything the payment reads (`Costs/ManaPaymentExchangeableTokens.cs`; CR 109.3, 601.2g, 605.3a, 613). Two are equal when their values before any effect, their current characteristics, their owner and controller, their tapped and summoning-sick status and their abilities match, nothing else has happened to either (`PermanentState.IsUnmarked`, `ObjectState.IsUnmarked`), and no spell, ability, trigger, replacement or effect refers to either object. A tap mana ability a static grant gave is compared by the permanent that grants it and the definition the bearers have (`TapGrant`), so tokens with equal grants are still counted. An attached Aura, a counter, damage, a choice, a copy effect or any other granted ability keeps a token on its own, and so does any effect on the board whose inputs only its own code knows. A token another cost could take is also kept on its own. Every activation still sacrifices one named token, and each later read is judged on the board without it. With such a group, mana of a color that neither the cost nor a price names counts as generic when nothing can read the pool (CR 106.4, 107.4b). `ExchangeableTokenStateTests` fails on a new member of either state until it is part of that check.

**A choice of which sources to use** (`ManaPaymentResolver.SelectSourcesAllowing`, a bot's) does not activate an output that another ability of the same source covers (`Costs/ManaPaymentCoveredOutputs.cs`; CR 601.2g, 106.4, 107.4b): the same tap or sacrifice and nothing else, and mana that pays all the other's pays, where a type neither the cost nor a price names counts as generic. A Treasure given two mana beside its printed one is so tried for two. The same sources pay either way, and the payment made from them chooses its own outputs, so the player's plan, the payable check and the prompt's list are not affected. It applies only where a condition and an amount are proved to stay, and not while anything can read the pool, an effect's reads are not described, or something watches or replaces mana being added.

### The mana spent to cast a spell (CR 601.2h; #5665)

`Mana/ManaSpent.cs` is the one record of the mana spent to cast a spell: the units the payment spent, each a `SpentMana` (type, source, snow, Treasure), built once from the payment's receipt in `PayCosts` (`CastProposal.Spent`) and stamped by `BecomeCast` (601.2i) on the `Spell` and on the card's `CastStamps`, so the permanent the spell becomes keeps it and a new object (CR 400.7) does not. Every other read derives from it: `TotalManaSpentThisCast` is its `Total` (no setter), `WasFreeCast` is it being empty, and colours, snow, Treasure and source are `OfColor`, `DistinctColors`, `Snow`, `Treasure` and `From`. Life paid for Phyrexian mana, tapped creatures (convoke) and exiled cards (delve) are no mana and are not in it. A cast without paying and a copy of a spell (CR 707.10) have `ManaSpent.None`. It holds values only, so a copy of a game shares it (`SimRebinder`). A payoff that asks about the mana spent ("{N} or more mana was spent", "if {R}{R} was spent", expend, converge) reads this record, and keeps no count of its own; `ManaSpentGuardTests` fails on a second place that makes or stamps one.

The Expend line for fixed damage to each opponent reads the casting tally and uses the existing damage funnel. It deals damage from the triggering ability's source to all of the firing controller's remaining opponents in one event (CR 700.14, 120.4, 608.2h).

**Mana from a Treasure** is a fact on the unit (`ManaUnit.Treasure`), set as the mana is produced from what its source is then (CR 106.3, 613.1d): the live layer-4 subtype while the source is that object on the battlefield, else its last known information (a Treasure sacrificed for its own mana, CR 608.2h). Name, token status and ability text say nothing. `ManaUnit.IsTreasureSource` is the one read. Every production path records it (activated and triggered mana abilities, effects that add mana), a payment's projected units carry it too (they are matched by equality), and a payment that ends or starts such a type effect, by an earlier activation or by the source's own cost, re-reads it once that cost is paid (`ManaPaymentState.MarkedAs`). It does so only while an effect that can add or remove the Treasure subtype is in force (`TreasuresCanChange`), so Urborg, Blood Moon or an animated land projects no board for it. `ManaSpent.Treasure` counts it over the committed spend. A search that only asks whether a cost is payable ignores it. **Which mana pays** (CR 601.2h): a spell the floating mana covers is paid without a prompt unless its payments differ in how much Treasure mana they spend (`ManaUnitSelection.TreasureSpendVaries`, also for a spell cast while something resolves); then the payment prompt is asked, `ManaUnitDto.Treasure` marks the units, and a plan names them. A program that only names sources has none to name then (`PaymentRequest.FloatingManaPays`). The search still counts equal sources whose mana differs only in the flag together, since it asks only what can be paid; each step keeps its own source's units. A recorded plan keeps the flag. That prompt carries `FloatingChoice` (`PaymentRequest.FloatingChoice`, null at every other): each kind of floating unit that some payment spends and each way to pay with them, from the resolutions `Payment.Validate` accepts, so a client offers the choice without working out rules. The prompt describes the payer's pool, also when another player makes the payer's decisions (CR 720.1).

**Expend (CR 700.14, #5665 step 2).** As a player spends mana to pay for a spell (CR 601.2h), the trigger manager matches each threshold the payment crosses. It reads the player's committed `ManaSpentOnSpellsThisTurn` and the units just spent. Each match keeps the source and its controller from the payment, so an ability from a permanent sacrificed for an additional cost after the mana was spent still triggers (CR 109.5, 113.7a, 603.2). A source that left during mana activation (CR 601.2g) misses the payment. `BecomeCast` adds the mana to the player's tally and publishes the captured firings through the pending queue (CR 601.2i, 603.3). Reversing the cast drops the captured matches and leaves the tally unchanged (CR 732.1). Activated ability costs and spell copies contribute no mana (CR 707.10). `ResetTurnTrackers` clears each tally at turn start, and a game copy carries it along with any pending or stacked firings. `ExpendTriggerFamily` reads the printed trigger into `TriggerDef.Expend`.

**Attacking and changing form (CR 603.4, 205.1a, 400.7, 514.2).** Nogi's trigger checks the number of Dragons its controller controls at declaration and again on resolution. The resolving ability changes its original battlefield object. It replaces the creature subtypes, sets base power and toughness and grants flying until cleanup. Its other types, color, supertypes, counters, and abilities remain available.

**Cast and draw (CR 601.2i, 603.2, 603.3a, 707.10, #6298).** When a spell finishes being cast, the trigger checks its controller and its card types on the stack, using the face and characteristics as cast. The ability goes above the spell and its controller draws one card when it resolves, subject to draw replacements. A spell copy put directly on the stack does not publish a cast event. The grammar admits this line for artifact, creature and enchantment spells.

**Noncreature or Dragon (CR 601.2i, 603.2, 702.73a).** The cast uses the chosen spell face and its effective characteristics. A noncreature kindred spell with changeling meets both alternatives in one cast and causes one firing. Firespitter Whelp's ability deals 1 damage to each opponent of the firing's controller simultaneously without choosing targets, with prevention and replacement applied per recipient (CR 113.7a, 120.4).

**Cast and optionally add a counter (CR 102.3, 122.1a, 400.7, 603.5, 608.2d).**
An opponent or any player casting a spell can trigger the ability. At resolution,
the firing's controller can choose to put one +1/+1 counter on the original
permanent if it is still the same object and the placement is allowed. Counter
replacements apply to the chosen placement, with the firing's controller as
the player who puts the counter.

**A rider on mana is data on the mana, not a record of the mana spent** (#5003 step 2, CR 106.6a, 603.7a). A line "When that mana is spent to cast a creature spell that shares a creature type with your commander, scry 1." is a `TapManaDef` with a `ManaRiderDef` (`Definitions/Frames/ManaRiderDef.cs`); the abilities it builds put a `ManaRider` on each unit of mana they make (`ManaUnit.Rider`), so the rider travels with the mana: the source may leave or change controller before the mana is spent (CR 113.7a). A rider made by `ManaRider.WhenCast` does nothing while the cost is paid. `PayCosts` keeps the riders of the units it spent that trigger on casting (`CastProposal.CastRiders`, one for each unit; no allocation when there are none), and `BecomeCast`, once the spell is on the stack, asks each for its trigger (`ManaRider.CastTrigger`, which reads the spell and the caster) and queues it (`TriggerManager.EnqueuePending`, CR 603.3b). Its source is the object that made the mana and its controller the player who spent it, so a stolen or copied permanent's mana is read for the player who casts. A cast that is reversed (CR 732.1) never reaches `BecomeCast`: no trigger, and the mana is back with its rider. `ManaSpent` holds no rider, because it lasts with the spell and is shared by copies of a game. The scope of the rider is also what payment prefers (`ManaUnitSelection`: mana whose rider applies to the spell is spent first). Another line of the shape ("When you spend this mana to cast a Dragon creature spell, scry 2") is another `ManaRiderDef` beside `ScryWhenCreatureSharesType`, built from the same `ManaRider.WhenCast`; "shares a creature type with" is `CreatureTypes.Share`, the one reading.

When a static ability retains a color as steps and phases end, `Player.EmptyManaPool` keeps each unit of that color with its original source, spend restriction, snow quality and rider. An unexpired duration stays in force. Mana retained past its own expiry empties at the next step or phase boundary without an active retention rule. The boundary reads who controls the active ability at that moment (CR 106.4, 500.5, 611.3a).

### The prompt for what pays part of the total (CR 601.2h, 702.51a, 702.66a, 702.126a; #5985)

`TotalCostPayments.ChooseAsync` asks, for each of delve, improvise and convoke the spell has, which objects pay for one mana each. The list (`Candidates`) holds every object that alone can pay for one mana of what is left; `Max` is the most that can pay together (the assignment's `Paid`; for delve and improvise the generic mana left; with escape, less the cards its cost exiles). So the list can be longer than `Max`, and a client must not assume that choosing every candidate is legal. The prompt carries a `TotalCostPaymentHint` (`ChoiceRequest.PaysPartOfTotal`): what a bot gives (`Recommended`), and `Refusal(picks)`, which `DeclarativeChoice.Check` asks beside the count and duplicate checks. A pick whose objects cannot each pay is refused and the prompt asked again, never trimmed to the ones that can.

`Costs/PartPaymentSearch.cs` is the one search for which objects pay (#5985 step 2): the offer (`ActivateManaAbilities.CanPay`) and the bot's recommendation both ask it, and it asks the mana resolver whether what is left is paid with those objects set aside (CR 601.2g-h). It groups interchangeable objects (same kind, same payer capability, same mana abilities) and chooses how many of each group pay, so it never lists subsets and the resolver is asked a bounded number of questions however many objects there are. A group whose members could each tap for mana to pay what they could pay stays out. `TotalCostPayments.SearchFor` builds it; `BotManaPolicy` says which mana a bot may use in the two tries it makes. The old prefix search (`Plans`, `Offered`) is gone.

### Convoke and the mana it pays (CR 702.51a; #3923)

`Costs/ConvokeAssignment.cs` is the one answer to which mana each creature tapped for convoke pays: {1}, a coloured symbol of its colour, or a hybrid or Phyrexian symbol with a half of its colour (CR 107.4e-f), never {C}, {S} or life. `Costs/PartPaymentSearch.cs` uses that assignment and the mana resolver to find payers for the locked total, reserving chosen objects so a mana ability cannot also use them (CR 601.2f–h).

Once the creatures are chosen, the caster sees a cancellable choice if there are multiple payable remainders with different mana requirements. Each option says what mana is left to pay. The bot and an empty answer take the first option, with remainders the bot's mana sources can pay listed first. The chosen remainder carries into mana payment and the assignment is checked again after mana abilities resolve. What convoke, improvise and delve pay with is held as the objects that were chosen: one that a mana ability moved out of its zone and back is a new object, and the cast is reversed (CR 400.7, 732.1; `ObjectPayment.Nomination`).

A static ability can give the keyword to spells ("Artifact spells you cast have convoke", Chief Engineer). Its definition is a layer 6 grant over `Selector.CardsIn(ZoneType.Stack, ...)`, and `LegacyBoard.CastCharacteristics` reads it for the offer, the choice and the payment (CR 601.2a, 611.3a). That read holds only the spell and the permanents that grant to it, so a definition whose filter asks about anything but the spell and its controller is refused. The grant is read again as costs are paid (CR 601.2h): a spell that lost convoke during mana abilities is reversed, and mana that takes sacrificing the only granter is not counted beside convoke (`TotalCostPayments.GranterNeededBy`).

Where a convoke spell's total has a hybrid or Phyrexian symbol and the caster has a creature to tap, `AnnounceChoices` asks for the nonhybrid cost and the life first (CR 601.2b), lists only announcements that can be paid and takes a single one without asking. The announced mana (`Costs/AnnouncedSymbols.cs`) replaces the symbols before increases, reductions and minimums are applied (CR 601.2f), so Trinisphere counts the mana left after life. Other spells announce nothing and keep their symbols until payment.

## The offer is the dry run of the stages (CR 117.1; #4604)

Every cast and activation stage has a `DryRun`: whether the step has a legal answer now, asking nobody and leaving the game as it was. `OfferDryRun` runs them in order, and what it refuses is not offered (`PriorityLegalActions`, which a person's client and the bots both read). A rule that can refuse a live step goes in that stage and is asked by both, never in the offer code (`OfferJudgesNothingGuardTests`). A cast an effect offers while it resolves (cascade, suspend, a copy of a card) asks `GameContext.WhyNotCastWhileResolving` before asking the player. An offered action that is then refused is a bug (`OfferedIsExecutableInvariant`).

`ExileUntilNonlandCastOrHand` exiles cards in library order through the first nonland. The optional cast happens during resolution, uses the mana value of the proposed spell, and still requires any mandatory additional costs (CR 118.9, 406.2, 608.2c, 608.2g). After a declined, cancelled or unavailable cast, the found card goes to hand if it is still the same object in exile. Earlier lands stay in exile.

## Playing a land (CR 116.2a, 305; #4867)

`Majik.Core/Game/LandPlay.cs` is the one judge and the one commit of a land play: the card is a land, it is the player's own main phase with an empty stack and a land play left, and the card is in their hand or a permission in `PlayPermissions.Lands` covers it where it is. The offer asks it as its dry run, and `PriorityLoop` and the back land face of a modal double-faced card ask it again before anything moves, so a seat that proposes an action the offer never listed is refused. A rule that can refuse a land play goes there; a land is never cast (CR 305.9, the 601.2a stage); `LandPlayGuardTests` fails on a second commit. An effect that puts a land onto the battlefield is not a land play (CR 305.4).

## Hideaway and the cards a permanent hides (CR 702.75a, 406.3, 607.2a; #5662)

`Abilities/Hideaway` is the keyword's enters trigger, registered in `KeywordTriggers` for any permanent (`KeywordEnforcement.BinderTrigger`; the family is `CardText/Families/HideawayKeywordFamily`). It shows the top N cards to the trigger's controller only (`HiddenZoneReveals`, the existing reveal prompt: no client change), takes that player's choice through `RevealAndChoose`, exiles it with `ZoneService.ExileFaceDown`, links it to the permanent (`ResolutionContext.RecordHiddenWith`, read back by `ResolutionContext.ExiledWith`) and puts the rest on the bottom through `Zones/LibraryBottom.PutInRandomOrder`, the one bottom-in-random-order helper (a shuffle from `GameRandomRegistry.ForOrder`, not a zone change). Who may look at a face-down exiled card is `Card.FaceDownExileLookers` and nothing else: snapshots, events and prompts read `MayLookAtFaceDownExile`, and the bot reads no other seat's hidden card. The link is flagged `LooksFollowControl`, so a later controller of the permanent joins the lookers (`Permanent.ChangedControlOnBattlefield`, CR 702.75a); a card that leaves exile stops being face down and loses its lookers. Those who controlled it before the card was exiled are lookers from the start: `PermanentState.PastControllers` is the object's control history, kept in its last known information when it has left (CR 608.2h). `WatcherForTomorrow`'s second line is the `LeavesSelf` trigger with `ReturnExiledToHand`, which returns only the cards the leaving object itself exiled (CR 400.7).

Playing the hidden card (#5662 step 2): `EffectDef.PlayExiledCard(If)` is "You may play the exiled card without paying its mana cost if <condition>" (the access line of the hideaway lands, `CardText/Families/PlayExiledCardActivationFamily`). The condition is asked as the ability resolves (CR 608.2c) by `ConditionDef.Holds`, with "you" the ability's controller and the source as its last known information (CR 608.2h); the costs were paid at activation (CR 602.2b) whether or not it holds. The card is one `ResolutionContext.ExiledWith(source)` returns, the object's own link and never another permanent's (CR 607.2a, 400.7). If several linked cards are playable, the controller chooses the next card to play or stops (CR 607.3, 608.2f–g). The effect rechecks the unplayed linked objects after each attempt. With only one playable card it asks the usual yes/no question. Either offer names a card only to a seat that may look at it. The bot checks the same condition and visible plays before choosing whether to activate. An unviewable card remains unknown to the bot. The legality check and play read the face that would be played while preserving the face-down exile record for other viewers and the move out of exile (CR 406.3a). A spell is cast through `GameContext.CastWhileResolving` with `EffectCast.WithoutPaying()` (timing is waived, CR 608.2g). A land is played through `GameContext.PlayLandWhileResolving`, which judges `LandPlay.WhyNot(..., byEffect: true)`: an effect cannot let a player play a land when it is not their turn (CR 305.3) or when they have no land play left (CR 305.2b), and that part of the effect is ignored; the step and the stack do not matter, and the play counts as the turn's land play. A modal double-faced card whose back is a land is offered as a cast or as that land. What the effect's conditions read is stored once: `TurnState` has each opponent's damage taken this turn (`MostDamageDealtToOneOpponent`, the one a #6301 "was dealt damage this turn" condition reads too) and the creatures each player declared as attackers in any combat (`CreaturesDeclaredAsAttackersBy`, CR 508.1; a creature that entered attacking was not declared and is not counted). Their `ObjectFilter` leaves are `ObjectFilter.LiveOnly`: asked of the live game by `LiveDefinition.Matches` and refused by the layer engine and by the static combat-rule readers (`LiveDefinition.Supports` is false). Rulings relied on: the Windbrisk Heights and Spinerock Knoll rulings (three different creatures declared in any combat; seven damage to one opponent from any sources, the Knoll need not have been on the battlefield); no published ruling covers the land timing, so it is the rules above.

Evercoat Ursine's combat damage trigger uses the same play permission. Its intervening condition checks whether that source incarnation and set of linked abilities has a card in exile both when it triggers and when it resolves (CR 603.4, 607.2a, 707.7). The controller may play one eligible card on each resolution. Other linked cards stay face down and can be played by a later trigger (CR 607.3).

A spell can increase the resolving controller's land-play allowance for the current turn (CR 305.2). The allowance changes before any following spell paragraph resolves (CR 608.2c), and the normal land-play action uses it after resolution. A fork carries each seat's land plays already used and any current turn allowance (CR 305.2a–b). The allowance expires in cleanup, and the tally resets when the next turn begins. CR 305.3 still requires the controller's own turn.

`StaticAdditionalLandPlayDef` contributes one to its current controller's allowance while the source is on the battlefield and has the ability (CR 305.2a, 611.3a). `LandDropTracker` compares the current allowance with the plays already used. A copy gets its own contribution, and a control change transfers the contribution without changing either player's tally.

## Ordered creature counts (CR 119.9, 121.2, 608.2c, 608.2h)

Shamanic Revelation's two printed paragraphs form one targetless `EffectDef.Sequence`. The draw fixes its count of creatures the spell's controller controls, then processes the individual draws and their replacements. The life-gain instruction counts again using the creatures' current controllers and effective power. `QuantityDef.Scaled` multiplies the qualifying count by four and sends the total through one life-gain replacement. The two paragraphs have separate proofs and must be present together in their printed order for the family to read either one.

## Turning a face-down permanent face up (CR 116.2b, 701.40b, 708.7; #3914)

Reality Shift combines the shared exile instruction with an instruction for the target's controller. After exile, the spell reads the same battlefield object's controller from last known information. If the target stays on the battlefield, it uses the current controller (CR 608.2c, 608.2h). Manifest puts that player's top card through the awaited entry transaction, so the affected player can answer any entry choice and a redirected move keeps the underlying card (CR 616.1, 701.40).

The client presents each offered cost to the controller, including when turning face up is the only available action. Cancelling payment leaves that player with priority and the card hidden. After a successful turn-up, the public `PermanentTurnedFaceUp` payload links `faceDownId` to `cardId`. Use that link to keep selection, combat, and attachments on the same permanent. Revealing a departing card does not send this event.

Saved commands rebind the permanent and payment route on the rebuilt prompt. Old command and bot decision tags still deserialize. As with other rules changes, recovery requires the same engine build. An old activation on the stack cannot be resumed as a special action.

A special action, not an ability: `Majik.Core/Game/TurnFaceUp.cs` is the one query that offers it, rechecks it as it is taken and pays for it, as `RoomDoor` does for a Room's door. Its controller takes it any time they have priority (no sorcery window, so also off their own turn and over a spell on the stack), pays the cost, and the permanent is face up at once: no stack entry, nothing to respond to, the same object (CR 708.8). `PermanentTurnedFaceUp` then tells the abilities that trigger on it, whichever way it was turned (this action, or an effect such as Hauntwoods Shrieker's through `ManifestedCreature.TryTurnFaceUp`); the triggers go on the stack before the actor gets priority again (CR 117.3c, 117.5). The permanent has no ability for it, so an effect that removes its abilities does not take it away (CR 708.2a). Today's routes are manifest, manifest dread and cloak (`ManifestedCreature.TurnUpManaCost`: the mana cost of the creature card it is; a card with no mana cost has an unpayable cost, CR 118.6); a Morph or Disguise route adds a `TurnFaceUp` offer, not a second way to turn up. On the wire it is `LegalActionsDto.TurnFaceUpOptions` answered by `TurnFaceUpCommand`, recorded and replayed with the way it was offered, like `UnlockDoorCommand`; for the bots, `PriorityAction.TurnFaceUp` comes from the same shared offers.

The affordability check and payment both reserve the face-down permanent, so a mana ability can sacrifice another eligible permanent and leave this one available to turn face up (CR 116.2b, 605.3a). A stale choice or unsuccessful payment reports the rejection to the acting seat through the priority action's usual notice.

A Morph card's turn-up price is data (CR 702.37a, #5977): `Definitions/Frames/FaceDownCastDef` holds the kind and one fixed mana price, and `Abilities/FaceDownCastAbility` is the static ability that carries it. A definition card gets it from the frame and any other build from `KeywordBinder`, which reads the printed line (the card data's keyword list has no price); a face-up copy has its own and a face-down object none (CR 707.2, 708.2). X and nonmana prices are not read (#5982). Nothing turns a permanent up from it yet (#5980), so every card that prints Morph stays refused (#5981).

Casting it face down (CR 702.37c, 708.2-4; #5979) is `Costs/FaceDownCastCost`, one more `IFaceCastCost`: the {3} is an alternative cost, and the spell is `SpellFace.FaceDown`, a 2/2 creature with no name, mana cost, colour, subtype or ability. `CastOptions` offers it (kind `Morph`) from the hand, from any permission that charges the card's own mana cost and while an effect that charges it resolves, never for a cast without paying the mana cost (CR 118.9a). Timing, permissions, restrictions and cost changes read that face, through `Card.ReadAsFace` before the proposal and the spell itself after it. `ProposeTheSpell` conceals the card before the stack entry or the move can be observed, under one alias kept to the battlefield; a cancelled cast gives the card back unrevealed, and leaving the stack for anywhere else reveals it (CR 708.9). A rules copy is an anonymous object with no card behind it.

## Cancelling a cast or activation (CR 601.2, 602.2b, 732.1)

`CancelCastCommand` (the one command, for casts and activations) backs out and rewinds: nothing is paid or tapped, nothing goes on the stack, no "cast"/"activated" event, and `PriorityLoop` asks the same player again. `RemoteAgent` lists it only at prompts that come before costs are paid:

- a **cast's** modes, X and targets (`Stack.BeingCast`) and its mana payment;
- a **non-mana activated or loyalty ability's** targets and X (and modes, should one be announced at activation), while `GameContext.ActivatingPlayer` is the player (set by `TurnDriver` through `GameContext.BeginActivation`, ended before the mana step), then its sacrifice-cost and mana prompts;
- never at **resolution-time** prompts (an ability or spell choosing on resolution, X at resolution, an upkeep payment) or a **triggered** ability's targets (CR 603.3d).

Dispatchers that collect targets must not swallow `CastCancelledException` as an illegal action (it is an `InvalidOperationException`): rethrow it so `PriorityLoop` sees it. Bots (`IPlayerAgent`s that are not `RemoteAgent`) never send it.

## Abilities + effects

Fixed spells that create one to four identical creature tokens use the same typed token creation effect as entry and death triggers. The spell's controller creates the cohort as one event after token replacements, including when the spell is a copy controlled by another player (CR 111.2–4, 608.2c, 614.16, 701.7a, 707.10).

Clifftop Lookout's enter effect reveals the library through the first land to all seats (CR 701.20a). The awaited move keeps that land tapped and applies its entry replacements. The other revealed cards go to the bottom in seeded random order without changing zones. If there is no land, every revealed card goes to the bottom (CR 110.5b, 401.4, 608.2c, 609.3, 614.12).

An owned self-entry trigger can use `SearchForLands` to find up to two basic lands. The search moves the chosen lands onto the battlefield tapped as one event and shuffles once even if none are found (CR 701.23b, 701.23h, 701.24a). A Dragon entry can return the resolving ability's source to its owner's hand. This move requires the original source object to still be on the battlefield (CR 400.3, 400.7). The whole-line reader reserves the non-self entry form spelled “When” for this exact Dragon-return frame (CR 603.1, 603.6a).

A private top-library creature selection shows only the looked-at cards to the firing's controller. The chooser may put one eligible creature onto the battlefield through the awaited move. The selected card's visibility follows its actual destination. The other looked-at objects go to the bottom in seeded random order (CR 400.7, 401.4, 603.3a, 608.2c, 701.20e).

`DestroyTargetFamily` reads Brontodon's whole `{1}, Sacrifice this creature` activation. The activation chooses one artifact or enchantment permanent, pays mana and sacrifices the source during announcement, then rechecks the target before the shared, awaited `EffectDef.Destroy` applies destruction and its replacements (CR 602.2b, 608.2b, 701.8).

A filtered enters trigger can create one creature token with printed power, toughness, colour and subtype, optionally with flying (#6546, CR 111.2, 111.3, 603.6a). `CreatureTokenEffectFamily` reads those characteristics into `EffectDef.CreateCreatureTokens`. The effect names the token after its subtypes followed by “Token” (CR 111.4). The proved frame watches for a nontoken creature of the printed kind under its controller. The firing keeps that controller after its source leaves. `TokenFactory.CreateOnBattlefieldAsync` processes the creation replacement and the token's entry (CR 113.7a, 603.3a, 614.16, 701.7a).

A creature token can be created with one typed ability of its own, printed in quotes: `EffectDef.CreateCreatureTokens.Abilities` (CR 111.3, 707.2). It is a triggered or activated frame with no link, bound to each token made, so a doubled token, a copy and a populated token have it, and "loses all abilities" removes it. `QuotedAbility` reads the quote against a card that stands for the token, whole or not at all. The abilities written so far are the token's unrestricted fixed self-pump activation and "When this token dies, create [a token]." whose token has at most that activation, printed in single quotes inside the double ones, so a quote is at most two levels deep (CR 603.6c, 700.4). They are proved on a death that makes one token (`SelfDeathAbilityTokenPartition`) and on a landfall (`LandfallCreatureTokenPartition`: one or two tokens of one or two creature types with no keyword, flying or defender; CR 603.6a, 603.2c). A line that ends in a quote has its full stop inside the quote.

An instruction that creates tokens for creatures attacking you counts the current combat entries that name the resolving controller as the attacked player (CR 109.5, 506.4, 508.1b, 508.4, 608.2h). The following prevention instruction registers one shield for the turn. It reads the damage source’s effective subtype and the combat damage flag for each intent (CR 510.2, 608.2c, 615.1, 615.12). The shield expires during cleanup (CR 514.2).

Esika's Chariot creates its two Cat Tokens in one instruction. Creation replacements see the total count, and all the
resulting tokens enter before their move events are announced (CR 614.16, 701.7a). A declared attack by the Chariot gives
each firing one controlled token target. At resolution the firing rechecks that target and copies its copiable values
through `TokenFactory.CreateCopiesAsync` (CR 508.3a, 603.3d, 608.2b, 707.2).

A fixed draw for the resolving controller uses `Fx.ControllerDraws` in a spell
template or legacy definition, or `EffectDef.Draw` in a typed spell definition.
Both await `Fx.DrawCardsAsync` with the live resolution. The draw count can
be replaced once for the instruction, then the affected seat receives any
replacement choice for each individual draw. Finish the replacement before
proceeding to the next draw or the next instruction (CR 109.5, 121.2, 121.6,
608.2c, 614, 616.1). A spell cast from exile or copied on the stack uses the
controller of that occurrence.

A draw by anyone else is `EffectDef.PlayersDraw`: `Drawers.Target` (a chosen player or opponent, `TargetSpec.Player()` or
`TargetSpec.Opponent()`) or `Drawers.Each` (each player or each opponent). The number is evaluated once for the resolving
controller, then each named player in turn order makes all their draws before the next starts (CR 109.5, 121.2c, 608.2h).
The "target player draws" and "each player draws" templates build the same node.

Damage a typed spell or ability deals is `EffectDef.DealDamage` (#6121), with the resolving object as the default source
(CR 120.1, 609.7). It deals through `DamageFunnel.DealTogetherAsync`, which
asks the replacement bus once with the live resolution, so the affected seat is asked to order two replacements of the damage
and the resolution waits for the answer with nothing dealt and no change checkpoint held (CR 616.1). What the replacements leave
(recipient, amount) is committed once by the code the synchronous entry commits with, after checking the recipient is still
there. While a spell resolves, the controller of its damage is the spell's, so a copy made by another player is that player's
(CR 707.10): lifelink's gain, infect's poison and "sources you control" read it from `DamageSourceInfo`.
While the affected seat is asked, the question is part of the saved game: a snapshot taken there resumes at the same question
and deals the damage once, a sandbox fork answers it on its own copy of the replacements and shields, and a seat that leaves
while it waits withdraws the question and the damage is not dealt (CR 800.4a). A fixed-damage spell record is generated into
this effect and proved in real games, beside the spell frame's proof, so no card writes this damage by hand.

An entry trigger can name its entrant as the dealer and read that same object's power on resolution. Warstorm Surge
uses the current power if the entrant is still there and its exact battlefield last known information if it left
(CR 208.3, 608.2h). The ability keeps its own controller and chosen target. The damage keeps the entrant's source
characteristics and goes through the damage funnel (CR 120.4, 120.7).

A singular combat hit trigger names one damage source. Curious Altisaur uses a controlled creature subtype and creates
one firing for each matching creature that actually deals combat damage to a player (CR 109.5, 510.2, 603.2c).
The trigger that says “one or more creatures” instead receives the grouped event for each damaged player.
The subtype trigger saves that player and the sum of the matching creatures' damage after prevention. The
“an opponent” form checks the damaged player's relationship to the trigger's controller before adding the hits
(CR 102.3, 109.5, 510.2, 603.2c).

A spell can name a legal target as its damage source. An instruction that deals damage equal to that target's power reads
the creature's current power on resolution, including an animated permanent's power. Both the dealer and the recipient must
remain legal targets. The damage uses the dealer's identity, lifelink and the source qualities checked by protection
(CR 120.7, 208.3, 400.7, 608.2b, 608.2h).
The trample-excess instruction compares that damage with lethal damage on the target creature, using its marked damage
and the dealer's deathtouch. It sends the excess to the target's current controller in the same damage event, before
replacement or prevention effects apply (CR 120.4a).

Damage one spell or ability deals to several recipients is one event, dealt by one `DamageFunnel.DealTogetherAsync` call
(CR 120.4), never a loop of single deals. Each entry names a recipient, an amount and, when it isn't the resolving object, a
source. The replacements of every entry are applied first, affected players in APNAP order (CR 101.4, 616.1), with nothing
dealt while a seat is asked. Then all of it is dealt at once: every recipient has its damage before the first damage trigger
or life-change event, and each lifelink source gains once (CR 702.15b). A replacement does its "instead" part through
`DamageIntent.InItsPlace` and a prevention its rider through `DamageIntent.Afterwards` (CR 614.6, 615.5), so neither acts
while later entries are still being judged. The call returns what each entry's recipient was dealt, in the order given.

"Deals N damage to each [group]" is `EffectDef.DealDamage` whose `Recipient` is an `Affected.Each`, with `Players` for
"and each player" or "and each opponent": the group is picked and a counted X (`QuantityDef.CountOf`) is evaluated once, as
the instruction starts (CR 608.2h). The `group-damage` family reads these lines of instants and sorceries.

When an instruction pairs several simultaneous fights, `Fx.FightTogetherAsync` checks each pair's current creature
objects and reads both powers before submitting one damage group (CR 400.7, 701.14, 120.4). The token-and-fight spell
names its opposing creatures before token creation and uses the committed token entry identities. The resolving player
chooses distinct pairings when choices remain. Excess tokens stay out of the fights. A departure retires the
pairing offer, keeps surviving pairs, and returns members of broken pairs to the available group. If the spell's chooser
has left, the resolution choice can be delegated (CR 608.2d, 608.2m, 800.4a,g). The damage group checks each pair again
after replacement choices and before commit. An invalid pair contributes neither direction of damage nor a fight event
(CR 120.4, 701.14b).

A player loses life or gets poison counters from an infect source (CR 120.3a-b). For a permanent,
`DamageFunnel.RecipientKindsOf` reads the current types (CR 613.1d, 712.8e). One `DamageIntent` names
all those types, so a replacement or prevention keyed on any one of them sees the whole amount.
A planeswalker loses loyalty (120.3c), a creature gets -1/-1 counters from wither or infect or has
damage marked otherwise (120.3d-e), and a battle loses defense (120.3h). For example, if an effect
adds creature to a planeswalker's types, wither removes loyalty and puts counters on it. Lifelink
gains life once for the damage dealt (120.3f). Spell keywords remain Majik-Gaming/majik#6159.

When a damage replacement reads “a creature you control”, `DamageIntent` reads the source's effective battlefield type and controller. A departed source uses the snapshot for its original object (CR 109.2, 400.7, 608.2h).

An entry-triggered damage instruction can give `EffectDef.DealDamage` the exact entering object as its dealer.
The ability's controller chooses the target and supplies "you" to a battlefield count as the instruction resolves
(CR 109.5, 603.3d, 608.2h). The damage funnel uses the dealer's current or last-known controller and qualities
for damage and its replacements (CR 120.7, 608.2h, 614.1).

Each occurrence of “target” creates one requirement. Its count bounds and relations to the source or another requirement live in TargetSpec. Within one requirement the picks must be distinct. Independent requirements may name the same object (CR 115.3, 601.2c). A counted effect reads all legal picks in its slot. A source joined to a targeted subject is affected as the same battlefield object and consumes no target position. An activation with zero optional picks resolves. An activation with targets resolves only if at least one remains legal (CR 400.7, 608.2b).

The targetability check reads the current characteristics of an ability's source while that object remains on the battlefield. Once it leaves, protection and hexproof from a quality use the snapshot for that exact source object (CR 400.7, 608.2b, 702.11d, 702.16b).

An effect that reads “the chosen creature” uses the earlier choice made by that source object. The choice is held by object identity and can be read from the source’s last-known information after it is sacrificed. A copy entering the battlefield makes its own choice (CR 607.2d, 614.12, 707.2). A stack copy keeps the original’s targets and can replace a target before announcement when the copying instruction allows it. A replacement keeps the unchanged targets’ identities (CR 115.7, 707.10c).

The target phrase reader builds a battlefield selector from the printed terms in `TargetSpec`. `TargetEvaluator` uses that selector to offer the choice and check it again on resolution (CR 601.2c, 602.2b, 608.2b). A status before a creature subtype list applies to the whole list. A list of statuses shares the noun that follows it. In "artifact creature or black creature", each branch keeps its own restriction. In "Saga or enchantment creature you control", either branch must be under the chooser's control. The reader refuses mixed nouns when it cannot establish the scope of a status or a trailing characteristic. A trailing "you control" or "an opponent controls" applies to every alternative ("Human or artifact an opponent controls", CR 102.2, 109.5); "an opponent" is a player on another side, never a teammate (CR 102.3).

Decimate requires four declarations, and the same artifact creature can fill both the artifact and creature slots.
After checking each slot's legality, the spell destroys the surviving objects simultaneously, with one attempt per
object (CR 115.3, 601.2c, 608.2b, 608.2f).

A typed target in your graveyard uses `Selector.CardsIn` with ownership outside the type and subtype alternatives. `TargetEvaluator` reads the chooser's graveyard and rechecks the held object on resolution (CR 109.5, 400.7, 608.2b). Returning that card to hand uses the same awaited zone move as other resolution effects. Paying a tap and sacrifice cost can move the source before that target is returned (CR 113.7a, 602.2b, 701.21a).

An expend trigger can declare zero or one permanent card from its firing controller's graveyard as it goes on the stack (CR 110.4a, 115.6, 603.3d). Choosing no card leaves the trigger with no target. A chosen card that leaves and returns has a new object identity and is illegal when the trigger resolves (CR 400.7, 608.2b).

"Attacking alone" reads the current attackers (CR 506.5). "Blocking this creature" reads the blocker assignment and the source object's identity (CR 509.1g, 509.4). A copied activation keeps its source, and an ability of a copied permanent uses the copy as its source (CR 707.2, 707.10b). "Commander" reads the designated card (CR 903.3).

The combat ledger records whether a declaration is the attacking object's first this turn (CR 400.7, 508.3a). Entering attacking adds no declaration (CR 508.4). Dethrone checks the directly attacked player's life against the other remaining players when the declaration occurs (CR 702.105). Scourge of the Throne's separate trigger checks its current attack and the life leader at both declaration and resolution (CR 603.4). It untaps the attacking creatures and schedules an extra combat through the shared phase queue (CR 500.8).

When a declared attack offers a mana payment during resolution, the firing's controller can use mana abilities then (CR 118.12, 608.2g). Each paid firing untaps the creatures currently attacking and schedules one combat phase (CR 701.26b, 500.8). This insertion leaves main phases on their existing schedule.

`Majik.Core/Abilities/` — the four ability shapes (`ActivatedAbility`, `TriggeredAbility` + `TriggerManager`, `StaticAbility` + `StaticAbilityManager`, `IReplacementEffect<T>` on the game's `ReplacementBus`, `Majik.Core/Effects/`) plus `ManaAbility`. Effects live under `Majik.Core/Effects/` (each `IEffect` is its own class; one-shot effects are also built inline via `Fx.Inline`). Costs (`Majik.Core/Costs/`), targeting (`Majik.Core/Targeting/`), spells (`Majik.Core/Spells/`) are separate subsystems composed by the cast and activation stages and by `ManaAbilityActivator` in `Majik.Core/Services/`.

The fixed team-pump template resolves through `EffectDef.ModifyPt`. `Affected.Each` reads current creature types and compares each permanent's controller with the resolving spell or ability's controller (CR 109.5, 707.10). It captures one group before registering the layer 7c bonuses together (CR 611.2c, 613.4c). A control change preserves the bonus for the same permanent. A later arrival or a returned object receives no bonus from that resolution (CR 400.7). Cleanup expires the effect (CR 514.2).

`QuantityDef.InView` reads the greatest effective power among the creatures the resolving controller controls. `EffectDef.WhereX` fixes that value before applying the instructions and floors the additive bonus at zero (CR 107.1b, 107.2, 608.2h, 611.2d). The keyword grant and power and toughness modifier share the group picked at resolution. A spell copy measures for its own controller when it resolves (CR 109.5, 707.10).

An instruction that draws for a filtered group counts those permanents when the draw starts. Each draw resolves through the shared draw and replacement path. When a following instruction uses the number of cards in hand, it reads the resolving controller's hand after those draws settle. An until-end-of-turn bonus keeps that value and the chosen set of affected objects through cleanup (CR 121.2, 514.2, 608.2c, 608.2h, 611.2c–d).

An end-step ability with a conditional draw can trigger before its controller meets the draw condition. The resolution reads the current greatest effective power and requires that the controller have a creature at that value, including a tie. The comparison distinguishes an empty group from a zero or negative greatest power (CR 107.1b, 208.3, 603.4, 608.2c). A counted counter placement measures a legal target at resolution, then passes the whole amount to the counter service (CR 122.6, 608.2b, 608.2h).

A granted ability's source is its bearer. Its "you" at resolution comes from `rc.Controller` or `rc.You(bearer)` (CR 109.5, 113.8, 603.3a). `GrantedAbilityPlayerCaptureGuardTests` checks that a builder uses the original player only to construct the ability. `RetireTriggeredAbility` removes its registration and preserves queued firings. `GrantedLeavesTheBattlefieldTriggerGuardTests` covers each grant route.

A static ability can give one quoted triggered ability to a battlefield group or to the attached permanent, beside marker keywords and one power and toughness change (`AbilityDef.Static` with `AbilityChange.AddAbilities`; CR 611.3a, 613.1f). `AbilityGrant` gives and takes it as the layers change who is affected, one trigger for each grant (CR 113.2c), and the permanent's controller controls it (CR 113.8, 603.3a). The granted trigger is matched on the board before a departure, so a granted "dies" trigger looks back (CR 603.10a). The `static-grant` family reads the group form (`<group> have "<quoted trigger>"`, with a change and keywords before the quote); an attached permanent has the frame and no family yet. A `TriggeredAbilityDef` uses the stack and is no mana ability, so a payment's projection treats granting one as adding no mana ability and no haste (CR 605.1b).

Sublime Archangel uses the same battlefield grant lifecycle for other creatures its controller controls. Its printed exalted and each granted instance use `Exalted.Build`, which checks the declaration for exactly one attacker and builds one trigger per bearer (CR 506.5, 508.1m, 702.83).

Each printed or granted Prowess instance has a separate battlefield trigger (CR 702.108). The printed binder counts occurrences and fills any deficit after checking the factory bindings. The definition materializer builds a trigger for each keyword entry, and token copies keep the intrinsic instances (CR 111.4, 613.1f, 707.2). Each firing names its source object so its layer 7c bonus applies only to that object and expires in cleanup (CR 400.7, 514.2, 613.4c). An explicit simulation stack snapshot carries each firing with its source and controller (CR 603.3a).

Exalted requires exactly one declared attacker in the combat. The source's current controller must control that attacker (CR 506.5, 508.4, 702.83). Each firing records that attacker's object reference. It gives that object +1/+1 through cleanup even if the creature left combat or the trigger's source left the battlefield (CR 113.7a, 514.2, 611.2c). A game copy rebinds the firing to its own attacker. A creature that returns to the battlefield after a zone change has a new object reference (CR 400.7).

`TriggerDef.ObjectAttacks` reads the attacking permanent's effective characteristics and controller at its declaration (CR 109.5, 508.3a, 613.1d). Each matching declaration retains that attacker and the firing's controller. A subsequent change to the attacker or source does not change that firing (CR 400.7, 603.3a, 113.7a). A permanent put into combat attacking does not declare an attack (CR 508.4).

### Protection from a chosen quality

"Protection from the color of your choice" (with colorless or artifacts where printed) is asked of its chooser as the spell or ability resolves, never at announcement and never defaulted (CR 608.2d, 702.16). `Effects/ChosenProtection.GrantChosenAsync` asks once for all recipients still on the battlefield; with none, it asks nothing (CR 608.2b). Bots answer through `ProtectionChoicePolicy`. `ChosenProtectionGuardTests` fails on a default picker or a cast mode.

### Casting from a single exile event

`ExileTopOfEachLibraryAndCastSpells` exiles the top card of each remaining player's library simultaneously. The trigger's controller can name the next spell to cast from that event's face-up exiled objects or stop. The shared casting pipeline checks the proposed face and any mandatory costs. Each cast can change the available targets and costs for the next offer. The permission ends with the resolution, and uncast cards stay in exile (CR 118.9, 400.7, 406.2, 608.2g, 709.3, 715.3).

### Treasures counted from a combat hit

A self combat hit that creates "that many" Treasures reads `QuantityDef.TriggeringCombatDamage` from that firing's
post-prevention receipt (CR 120.4, 510.2, 603.2, 615.6). Each firing creates one batch for its controller through
`EffectDef.CreatePredefinedTokens`, with the printed tapped state (CR 111.2, 111.10a, 603.3a, 614.16).
The reader binds "that many" only inside this self-hit frame.

### Damage received by a permanent

A typed "whenever this creature is dealt damage" frame sees one occurrence per recipient in each simultaneous combat damage step or noncombat damage instruction (CR 120.4, 510.2, 603.2). The damage funnel combines positive committed amounts for the exact permanent incarnation and captures the firing's controller at the damage event (CR 400.7, 113.7a). The individual hits still carry their sources and last known information for abilities such as Phyrexian Obliterator's. A fully prevented hit contributes no damage occurrence (CR 615.6).

### Targeting a commander with an activated grant

A target described as "commander" checks the game's commander designation on the permanent and uses the normal target-incarnation recheck when the ability resolves (CR 903.3, 400.7, 608.2b). Witch's Clinic pays mana and taps through the activation frame. Its lifelink grant follows the chosen battlefield object until cleanup (CR 602.2, 702.15, 514.2).

### Combat haste gated by total power

An own-combat trigger can read the total effective power of its controller's creatures through its intervening condition (CR 107.1b, 208.1, 507.2, 603.4). Surrak checks that sum when combat begins and again when the ability resolves. A resolving ability uses its firing's controller and the usual target recheck before granting haste until cleanup (CR 603.3a, 608.2b, 702.10, 514.2).

### Block triggers and flanking

Combat reports one internal `AttackerBlockedByCreature` occurrence per new attacker and blocker pair after recording the block (CR 509.3d). It records both battlefield object references. A creature put onto the battlefield blocking forms a pair under CR 509.4. The occurrence marks that entry separately from a declared block.

Flanking creates one ability per instance in each pair whose blocker lacks flanking (CR 702.25). The Ring at three or more tempts uses the same event for its bearer. Each firing keeps its own blocker and can be countered independently. Its delayed sacrifice names that battlefield object until the end of combat (CR 400.7, 511.2, 603.7c).

A card's "attacks or blocks", "blocks a creature", "becomes blocked" and "blocks or becomes blocked by a creature" trigger is one of the conditions in `Abilities/Triggers.cs`, never a listener of its own on a block event (`BlockTriggerConditionGuardTests`). Each firing names its creature as `TriggeringObject`, the effect reads only that (CR 113.7a, 400.7), and a filter on the other creature is read as the pair is made (CR 509.3f).

| Condition | Fires once | Rule |
| --- | --- | --- |
| `AttacksOrBlocksSelf` | for the attack, or for the declaration it blocks in; never for one put attacking or blocking | 508.3a, 509.3a |
| `BlocksACreatureSelf` | for each attacker it is declared blocking | 509.3b |
| `BecomesBlockedSelf` | as it becomes blocked, however many block it | 509.3c |
| `BecomesBlockedByACreature` | for each creature that becomes a blocker of a matching attacker | 509.3d |
| `BlocksOrBecomesBlockedByACreatureSelf` | for each creature it is declared blocking and each that becomes a blocker of it | 509.3b, 509.3d |

The order prompt and stack show the other creature for each block pair. They use its public name at the time of display, its last known name if it left, or a generic label for a face-down creature (CR 708.2).

The six card factories have no restore program for these triggers, so a game copy reports a waiting or stacked firing as unsupported (Majik-Gaming/majik#5533). A delayed ability such a firing creates ("destroy that creature at end of combat", `EndOfCombat.Do`) is reported as unsupported even before it triggers.

`EndOfCombat.Exile` creates a one-shot trigger for the next end of combat (CR 511.2, 603.7b). Geist of Saint Traft and Kari Zev use it for their attacking tokens. Its program retains the creation-time fence, and a fork's binder maps the source, player and each tracked object for a registration, pending firing or stacked entry. It exiles the surviving battlefield objects together (CR 603.7c, 400.7). The registration is consumed when the event matches, so a countered firing cannot recur in another combat.

`NextEndStep.ReturnToCommand` uses the same typed binding for one battlefield object. The trigger waits through cleanup until the first end step that begins after registration, even if that step is on another player's turn (CR 513.1–2, 603.7b). It moves that incarnation through the normal replacement pipeline to its owner's command zone (CR 400.7, 603.7c, 614). Copies keep the same object reference and resolve as separate stack entries (CR 707.10).

`EffectDef.MayPutOwnedCommander` offers only the resolving controller's designated commanders currently in their command zone (CR 608.2d, 903.3). It checks the selected incarnation after the prompt and waits for the move and its replacements. The haste grant and delayed return use the committed battlefield incarnation (CR 400.7, 614.6). Command-zone tax counts casts from that zone (CR 903.8).

Each fixed Bushido instance watches the whole blockers declaration (CR 509.3a, 509.3c, 702.45). An effect that puts a creature onto the battlefield blocking can trigger the attacker's Bushido when it first becomes blocked. Each firing records its bearer's battlefield object and applies its own +N/+N through cleanup, including when the same object leaves combat or changes controller (CR 400.7, 506.4, 514.2). Game copies carry both waiting and stacked firings. Printed numbers and their multiplicity are copiable values. Layer 6 grants add independent instances (CR 613.1f, 707.2).

A keyword that is a triggered ability built from its bearer alone (melee, exalted, battle cry) is built only through `KeywordTriggers`. The binder, a definition's keyword line and its copies, `GrantedAbility.Keyword`, a timed or conditional `GrantKeywords`, all read that one map, so each of those routes gives the trigger with the keyword (CR 613.1f, 707.2). A layer part that only adds the keyword's name (`AbilityEffects.GrantUntilEndOfTurn`, `Grant`, `AbilityChange.AddKeywords`) gives a marker and no trigger, so a card must not grant one of these keywords that way (Majik-Gaming/majik#4034). Melee counts the opponents a creature was declared attacking from `CombatState.OpponentsAttackedBy`: players, not their planeswalkers or battles, and not creatures put onto the battlefield attacking, in this combat only (CR 508.4, 508.6, 511.3, 702.121a). A new combat keyword of this shape adds a row to the map, not a route.

Fixed Soulshift uses the numbered `KeywordTriggers` entry (CR 702.46). Its copiable `ThisLeavesTheBattlefield.Dies` condition uses the bearer and controller immediately before an actual move to the graveyard (CR 603.3a, 603.10a). Each instance chooses one Spirit card from that controller's graveyard as it goes on the stack. The bearer can be chosen if its new graveyard object qualifies. Resolution rechecks that object before asking whether to return it (CR 400.7, 603.3d, 603.5, 608.2b).

An optional amount paid during resolution uses the ordinary payment plan for the chosen amount of the printed color. Declining produces no receipt. Acknowledging a zero payment completes the action (CR 118.3a, 118.5). A typed reflexive trigger queues a separate firing with the payment amount and the creator's original source and controller. Its target is chosen as it goes on the stack, and a copy can keep or change that target while carrying the original payment (CR 603.7e, 603.12, 707.10).

A battlefield-to-graveyard self-return trigger keeps the source's departing reference. The return finds the immediate graveyard object of that move and puts it in its owner's hand (CR 400.3, 400.7e, 603.6c). A token can fire the trigger before state-based actions remove it (CR 111.7).

A creature's own "as long as" static is `ConditionalSelfStaticFamily` (`conditional-self-static`): an `AbilityDef.Static` over `Selector.SourceMatching(condition)` with the power and toughness change, the keywords and at most one quoted triggered ability, in either word order (CR 604.1, 611.3a, 613.1f). The condition is decided when the effect's first part applies, and a false condition leaves the ability in place (CR 613.6, 611.3a). A line whose condition reads power, toughness, abilities or a supertype, or whose quote is not read whole, stays unread. The source can also become "a [creature type] with base power and toughness N/M" with keywords and a quoted activation that pumps a group (partition `animation`): `TypeChange.Remove` of every creature type and `TypeChange.Add` of the printed one keep every other type and subtype (CR 205.1a, 205.1b), in layer 4, with the base power and toughness in 7b and the abilities in 6 (CR 613.6). The line is read only where the card says it loses all other creature types, and only for a quote the source writer can write (mana cost alone, a group pump until end of turn). The granted ability is built by `GrantedAbility.Activated`, as for a group's quoted activation. "You control your commander" is `ConditionDef.YouControlYourCommander`: a permanent you control that you own and that is a commander (CR 903.3); it can also be asked of a player who is casting a spell. "Two or more nonland permanents entered the battlefield under your control this turn" (Celebration, CR 207.2c) is `ConditionDef.NonlandPermanentsEnteredUnderYourControl`, a count of entries in `TurnState` (CR 400.7, 110.2). `ZoneService` records it once for each event, after the entrants are on the battlefield and before grants are reconciled or any arrival is matched, judging each entrant's types on the new board (CR 613); a condition asked as a triggered ability's "if" therefore sees the entry that matched it (CR 603.4). Use it, not `PermanentsEnteredThisTurn`, which is a set of objects, wherever entries are counted.

A card definition's triggered ability is `TriggeredAbilityDef(TriggerDef when, EffectDef effect, targets)` (CR 603.1). The `TriggerDef` cases are the printed conditions (it enters, it attacks, it deals combat damage to an opponent, your creatures deal combat damage to a player, one of your steps begins); a new condition adds a case there, not a factory. A target phrase bounded by "mana value X or less" uses `Selector.Described(phrase, QuantityDef)`, which counts X as the target is chosen and again as the ability resolves (CR 601.2c, 603.3d, 608.2b). A delayed triggered ability that waits only for the rest of the turn sets `ExpiresAtCleanup` (CR 603.7b).

A self-entry or declared-attack goad trigger announces one unrestricted creature target through the trigger drain (CR 115, 603.3d). After the target recheck, the typed goad effect applies that slot through the game's shared goad designation until the firing controller's next turn (CR 608.2b, 701.15). A creature entering attacking has an entry, but makes no attack declaration (CR 508.4).

"Whenever a goaded creature attacks" is `TriggerDef.ObjectAttacks` for any player's creature that is goaded as it is declared: one firing for each, never re-asked at resolution (CR 508.3a, 603.2c, 701.15). "It deals N damage to its controller" uses that creature as the dealer and reads its controller as the ability resolves, or its last known controller (`Affected.TriggeringPermanentController`, CR 608.2h).

A Vehicle's attack trigger can announce one target, create a cohort, then deal damage from a live subtype count. The sole target must still be legal before either instruction runs. The entry batch completes before the damage instruction counts the firing controller's permanents (CR 603.3d, 608.2b–c, 608.2h).

A resolved Raging Ravine animation grants one attack trigger through `AbilityEffects.Gains` in layer 6 (CR 113.2c, 613.1f). Each grant applies to the animated object's incarnation. Cleanup ends the grants and the animation (CR 514.2). An already pending trigger keeps its source reference and resolves independently. The legacy quoted attack binder uses the same grant lifecycle.

The shared `Triggers` builders declare when a zone-change condition reads the game. After replacements and entry choices determine the actual moves, `TriggerManager` matches battlefield departures, graveyard departures, sacrifices and visible objects moving to a hand or library on the intact board (CR 603.10a). It checks the effective printed, copied and granted abilities in their functional zones and retains each matching occurrence, its captured values, source object and controller (CR 113.6, 603.3a, 613.1f, 707.2). Ordinary abilities and graveyard-from-anywhere abilities match after every object moves (CR 603.6a, 603.6c). A token retains its intrinsic text until state-based actions remove it (CR 111.7). A one-shot delayed ability's controller chooses among simultaneous matching occurrences (CR 603.7b). A move contributed by a replacement belongs to the same event on both move paths (CR 614.6). A “one or more” ability fires once for simultaneous qualifying moves and again for a separate event, even before anyone receives priority (CR 603.2c). Each move retains the players who could see the departing object, including public library reveals, private looks and hand reveals (CR 603.10a). Firings are published with the move and go on the stack at the usual priority boundary. An intervening condition is checked at trigger time using the new occurrence's source and controller. The resolution check uses those same captured values (CR 603.3a, 603.4).

"Whenever [~ or] [a/another] [permanent] dies" is `TriggerDef.ObjectLeaves` (CR 603.6c, 603.10a, 700.4). It matches on the intact board, so `What` is asked of the permanent as it was, and a source leaving in the same move sees the others. It has no "it": the card in the graveyard is a new object (CR 400.7). `PermanentPhrase` reads the noun with `departure: true`, which admits only words it can answer for a departing permanent (types, subtypes, "with toughness N or greater", tokens, +1/+1 counters). Its lines are proved by `WatchedEventPartition`.

`TriggeredAbilityDef.FunctionsIn` gives a typed trigger its active zone (CR 113.6m). A graveyard ability that offers mana to return its own card asks through `ResolutionPayment` as the ability resolves (CR 118.12, 605.3a). On payment it moves that exact source object from the payer's graveyard to hand through `ZoneService` (CR 109.5, 400.3, 400.7). The payment instruction still resolves after the source moves (CR 113.7a, 608.2c).

Frontier Siege uses the linked entry choice for its two branches (CR 607.2m, 614.12c). Khans triggers at the start of each of the controller's main phases, including additional mains (CR 505.1). Dragons captures each creature that enters with flying and announces its target as the trigger goes on the stack. Its controller chooses whether to fight at resolution. The fight uses both original battlefield objects and checks target legality after the choice (CR 400.7, 603.3d, 603.5, 608.2b, 701.14).

A hand-cast library reveal uses the spell mana value fixed when its face and X are announced. The cast event supplies that value after payment, and the firing retains it if the original spell leaves the stack. The controller publicly reveals that many cards from the top of their library, may cast one eligible spell during resolution using a permission restricted to that revealed library object, and puts the remaining original cards on the bottom in seeded random order (CR 202.3e, 601.2i, 608.2g, 701.20a).

An optional discard followed by “If you do, draw” offers one resolution payment to the firing's controller. Once that player pays by choosing and discarding a card, the typed draw runs in order (CR 118.12, 121.2, 603.5, 608.2c). The cost question belongs to the payment, and the hand choice stays private to the payer.

`EffectDef.OptionalBehold` offers the firing's controller a resolution payment through `Behold.MayAsync`. A qualifying permanent they control or a qualifying card they reveal from hand pays for the typed follow-up instruction (CR 118.12, 603.5, 701.4). Other seats see the chosen hand card for the reveal window.

Path of Discovery pairs `TriggerDef.ObjectEnters` with `EffectDef.ExploreTriggeringPermanent`. Each firing names one entrant's battlefield incarnation (CR 603.2c, 400.7). `ExploreAction` publishes the public library reveal before moving a land or putting a counter on the explorer. It uses the explorer's current controller or its last battlefield controller if it left (CR 701.44), and `CreatureExploredEvent.ExploredObject` names that exact incarnation.

A creature's self-entry monarch trigger gives its firing's controller the crown through the shared monarch action (CR 109.5, 603.3a, 724.3). Skyline Despot creates its Dragon at that controller's upkeep only if that player is the monarch when the trigger would fire and again when it resolves (CR 603.4).

Explicitly enqueueing a typed modal trigger while its earlier firing is unresolved gives the new firing its own identity and source stamp. APNAP groups it by its captured controller, and the chosen order carries the same firing objects onto the stack (CR 400.7, 603.3a–c). Replay identifies a modal order option by its stamped source, incarnation, controller and the firing's own creation slot. The occurrence counts offers with that same binding.

A mandatory choose-one typed trigger uses the existing mode prompt before the stack entry is published (CR 603.3c, 700.2b). The trigger offers modes whose independent target requirements can be met for that firing, using the saved triggering player when a selector names that player. `ModalTargetLayout` lays out the spell's or trigger's requirements in printed order, with empty slots for unchosen modes (CR 700.2c). Effects read the chosen mode's own slots. Resolution rechecks the held targets against the requirements of the announced mode (CR 400.7, 608.2b). A game fork carries the announced choice, proof trace and held target identities, and a firing that still waits makes its choices in the fork. Replay uses the recorded mode and target answers through the existing prompt contract.

Each typed modal firing has its own identity from the time it is queued (CR 603.3). `OntoTheStack.CopyTriggeredMode` takes a live entry and gives the copy a fresh identity and its own controller. The copy carries the entry's announced mode, source incarnation, triggering event data and held targets (CR 700.2g, 707.10, 707.10b). When an instruction permits new targets, `CopyTriggeredModeAsync` uses `TargetChange` for the chosen mode's existing target positions before the shared stack publisher announces the copy (CR 707.10c).

A replacement can add a battlefield entry to the zone event being prepared through either token creation API. The enclosing operation prepares the contributed entrants and their choices on the same board. A nested awaited move returns after enlisting its objects. Entry callbacks and the creation result list reflect the committed entrants when the enclosing operation finishes. If a seat leaves during preparation, the retry retains completed one-shot replacements and the identity of each object a replacement contributed. A one-shot replacement applied to a contributed entrant therefore still applies to that same entrant (CR 614.5, 616.1, 800.4a). A bulk instruction across several graveyards submits all its cards together, so a look-back condition counts the event once (CR 603.2c, 603.10a).

A typed choose-one trigger with `EachModeOncePerTurn` checks the source incarnation's turn ledger alongside target
legality (CR 400.7, 603.3c, 700.2b). The ledger identifies the registered ability and the mode's printed position. Its
waiting firings share it even if the ability is lost, the source changes controller, or the source leaves. A mode is
recorded when the firing goes on the stack. Countering it leaves the recorded choice in place. A copy of that stack
entry keeps the announced mode and records no additional choice (CR 707.10). A returned source or new permanent copy
starts with its own history. A game fork maps the current incarnation to its own ledger and copies each detached
ledger once for its waiting firings.

For a typed upkeep trigger such as Colossal Majesty's or a self-entry trigger such as Garruk's Uprising's, `TriggeredAbilityDef.If` checks the firing controller's battlefield when the event matches and again when the ability resolves (CR 603.3a, 603.4). The check uses current creature types and power after continuous effects (CR 613.1d, 613.1g, 613.4). A change to the source after triggering leaves the firing's controller intact (CR 113.7a, 113.8). A game fork carries the condition as definition data and checks its own board when the restored firing resolves.

`TriggerDef.AttacksSelf.While` qualifies the attack declaration. It checks who controls the attacker and the permanents as they exist at that declaration (CR 508.3a, 109.5). A firing that already qualified resolves with its saved controller and source object. A stun counter placed on that source follows the normal counter replacement and untap rules (CR 400.7, 122.1d, 122.6).

A resolution instruction about the power of a triggering spell reads its captured cast occurrence as it reaches that instruction (CR 608.2c, 608.2h). Each conditional checks the spell's current power on the stack or the power frozen when it left. Damage that uses the ability source's power reads the source then, including its exact battlefield snapshot after departure. The damage funnel handles one event for all live opponents in APNAP order (CR 101.4, 102.3, 120.4, 800.4a).

A typed optional draw trigger carries its question with the firing's program. The firing controller answers once on resolution (CR 603.5). A draw prohibition prevents the choice. An empty library still allows acceptance and may cause a loss at the next state-based action check. An accepted draw goes through the usual draw replacement path (CR 121.3–4, 608.2d, 614.11).

Positive damage matches a damage-received trigger using the live source at delivery, before state-based actions (CR 120.8, 603.2, 603.10a, 704.3). The firing retains its controller, source object and damage amount. The shared damage ability declares its one required target at construction. The trigger drain collects the choice before priority and resolution rechecks it against the same specification (CR 603.3d, 608.2b). The damage funnel returns the actual recipient after replacements. Screaming Nemesis applies the life-gain prohibition to the player dealt damage this way (CR 119.7, 614.17).

When simultaneous fights need replacement choices, the damage funnel reserves finite and one-shot shields while preparing the hits. A departure that clears an earlier reservation sends the affected hits through APNAP order again. The committed hits spend their reservations before any replacement effect or rider acts on the game (CR 120.4b, 615.5–8, 616.1, 701.14b, 800.4a).

After collecting a trigger's targets, the drain processes pending concessions before announcing the choice. It skips the departing player's remaining triggers even if players have already ordered them. The target check excludes departed seats from subsequent prompts and from legal targets at resolution (CR 104.3a, 800.4a, 800.4d, 608.2b).

The printed Max speed paragraph is a single copiable static grant (CR 702.178a, 707.2). Its child can trigger while present. An already-fired child resolves independently of the grant (CR 113.7a). A simulation fork preserves the pending firing with its source and controller. Reconstruction of card abilities already on the stack is tracked in #5533.

A scry or surveil instruction enters through `ScryAction.RunAsync` or `SurveilAction.RunAsync`. The acting player orders replacements on `LibraryActionIntent` before the engine looks at their library (CR 614.5, 616.1). A converted draw uses both draw tiers. A surviving action reports its instructed count and the cards actually seen, including a positive instruction on an empty library (CR 701.22, 701.25). Simultaneous scries collect all partitions in APNAP order before moving cards.

### Once each turn

What an object did this turn is kept on the object with the turn it happened in, so a new turn, whoever's it is,
starts over without anything listening for it (CR 500.1), a new object has not done it (CR 400.7), and a copy of
the game carries it. "Activate only once each turn" is `ActivatedAbility.OnceEachTurn` or
`ManaAbility.OnceEachTurnLine` (CR 602.5b). "This ability triggers only once each turn" is
`TriggeredAbility.OnceEachTurnLine` (`TimesEachTurn` for "twice"): the printed line is the key, a grant puts its
source in the key, the use is counted when the ability triggers (a failed intervening "if" uses nothing, a countered
ability has been used), and a firing withdrawn by a reversed action gives it back (CR 603.2, 732.1). "For the first
time each turn" targeting triggers use the same ledger. A card build never subscribes to
`TurnStartedEvent` to reset a counter of its own (`OnceEachTurnTriggerGuardTests`).

A cost that returns a permanent you control is `ReturnPermanentYouControlCost`; the player chooses which
(CR 601.2h).

### Equipment entry

The ordinary deck binder gives printed living weapon, For Mirrodin!, and Job select
the same enters trigger with a keyword-specific token (Rules 702.92a, 702.163a, 702.182a).
The firing's controller creates a 0/0 black Phyrexian Germ Token, a 2/2 red Rebel Token,
or a 1/1 colorless Hero Token, respectively (Rules 111.4 and 603.3a).
The awaited token operation applies the creation replacements and
commits one entry event before the Equipment attaches. It identifies each actual
entrant by its battlefield incarnation (Rule 400.7).

If more than one of those entrants is a legal bearer, the Equipment's current controller
chooses one without targeting (Rules 301.5c and 701.3). An illegal attachment leaves the
former bearer in place. The trigger still creates tokens if the Equipment has left the
battlefield. State-based actions check the tokens after resolution (Rules 113.7a and 704.4).

An activated ability that attaches its source to its target sets
`ActivatedAbility.AttachesSourceToTarget` (equip does; a hand-written attach sets it).
Aiming it at the current bearer is legal and does nothing (Rules 602.2 and 701.3b), so
the engine offers it to a person and the bot skips it when its own target choice, asked
over `ActivationTargetPreview`, names that bearer (#3895).

Spell-local generic reductions read the caster’s current board or all live seats as specified by the printed ability. Affinity and undaunted each contribute once per printed occurrence (CR 601.2f, 702.41, 702.125).

A creature type chosen as an artifact enters can link a spell discount and an upkeep look (CR 205.3m, 607.2d, 614.12). The exact object and copy of its abilities supply the choice, including the last known choice for an ability already on the stack (CR 400.7, 608.2h, 607.5a). Only creature spells qualify for the discount. The upkeep look shows just the top card to its controller, and an accepted matching creature card is revealed publicly before moving to hand (CR 601.2f, 701.20).

An attack bound to the greatest mana value among controlled artifacts reads their effective types and mana values once at resolution. The resulting power bonus expires during cleanup (CR 514.2). Expend can announce an optional artifact target while putting the ability on the stack. A conditional control grant tracks the exact source and its firing controller, so the grant ends if that player loses control and cannot return with a new source incarnation (CR 202.3, 603.3d, 608.2h, 611.2b, 611.2d, 700.14).

A resolved effect can also end several changes with its source: `EffectDef.GainControl` with a `Duration`, `EffectDef.LoseAllAbilities` and `EffectDef.RestrictCombat` with a `Duration` (attack, block or both) each bind the exact source and target as they resolve. Each restriction is one effect (`RuleEffects.CantWhile`), every part of one checkpoint ends together, and none begins when the source has already left (CR 611.2b, 400.7). The older `RuleEffects.Cant(..., untilEndOfTurn: false)` tracks no object and is not a conditional restriction.

Each row of the turn's damage (`TurnState.DamageDealt`) records the controller of the source as the damage was dealt (`SourceController`, CR 109.5, 608.2h). `QuantityDef.DamageDealtToSourceByThatPlayer` sums the rows dealt to the object that was the ability's source (CR 400.7) for one player, and `EffectDef.PlayersDraw` fixes each drawer's number before anyone draws (CR 121.2c). `LeavesDamageDrawPartition` reads the leaves-the-battlefield line that uses them (CR 603.10a).
