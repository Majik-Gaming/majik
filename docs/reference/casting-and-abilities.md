# Casting, activating and abilities

The cast pipeline, activation, the priority offer, land plays, cancelling, and the shapes of abilities and effects. The rules an agent must follow are in `CLAUDE.md`; this file is the detail. Edit this file, not `CLAUDE.md`, when a change alters what it says.

## Casting a spell (CR 601.2)

`Majik.Core/Game/Casting/CastPipeline.cs` is the one way a spell is cast: one `ICastStage` per step 601.2a to 601.2i, each passing a `CastProposal` on. A dispatcher hands `SpellCastFlow.CastAsync` the card, the announced costs and a `CastPayment`; it computes no total and asks for no payment itself. The total is locked in at 601.2f, after targets. The player chooses mana abilities in 601.2g, then chooses the remaining objects and pays the locked total in 601.2h (`CastPipelineGuardTests`). A stage that changes the game records how to undo it in the `ProposalJournal`; any refusal reverses the journal and publishes `CastReversedEvent`, naming what CR 734.1 does not let it take back (`ProducedMana.Reverse` is the one mana-ability reversal, for casts and activations). A new cost of casting is an `IAdditionalCost` added in 601.2b (`IAddsManaToTotalCost` when it is mana, `IPaysPartOfTotal` when it pays part of the total), never a second payment.

An optional cast price belongs to the announced face. The cast offer attaches it to each permitted route, including casts during resolution. An escalation offer fixes the number of modes. Entwine expands the choice to every printed mode. The same proposal checks targets and pays the whole cost with taxes, reductions and other payments (CR 118.9d, 601.2b–h, 702.42a, 702.120a).

Paid buyback supplies a replacement for the resolving spell's move. The existing replacement order applies, and flashback still sends the card to exile if its destination becomes the hand. Copies keep announced modes and disappear after resolution (CR 608.2n, 616.1, 702.27a, 702.34a, 707.10).

The casting journal shares the dispatcher's checkpoint for the physical card. Reversal restores that card and any live reveal before it publishes `CastReversedEvent`, including when a modal back face stood in for the card (CR 712.6a, 734.1). A shuffle after reversal ends the reveal and leaves the new object in its shuffled position (CR 701.20d).

Discover binds its resolving cast permission to the face-up exile incarnation (CR 400.7, 608.2g, 701.57a). The cast checkpoint checks it after the choice of ways, after announcement, and before committing the spell. Reversal leaves a later incarnation in its current zone.

A counter followed by an optional cast uses the committed exile result (CR 400.7j, 608.2g, 701.6a). The resolving ability's controller can cast that exact card through the ordinary resolving cast offer. The caster declares a new spell, including its face, targets and additional costs, while the ability is still resolving.

A Discover follow-up receives the discovered card's mana value after the cast or hand choice, the random bottom move, and the completion event. A spell cast this way supplies its chosen face's value through its exact stack entry, with the observed stack value as last-known information if it leaves. A card put into hand or returned with the misses uses its exile value. The follow-up's count is scoped to that instruction (CR 400.7h, 608.2c, 608.2h, 701.57c).

A printed battlefield cost adjustment is a `CostModifierDef`. Each occurrence materializes a `CostModifierAbility` through the frame host. At each quote `CostReduction.GetEffectiveCost` reads current abilities and the active player in the calling game (CR 601.2f, 118.7). Direct callers use the caster's attached game. An off-turn condition compares the caster with that active player, regardless of who controls the source. The locked payment survives a change of source.

A spell that costs less per opponent attacked reads the caster's turn history as its cost is determined (CR 508.6, 601.2f, 800.4i). Attacking one player in several combats earns one reduction, and that player still counts after leaving the game. An attack on a planeswalker or battle contributes zero.

For Monstrous Onslaught, the caster's greatest effective creature power caps the optional target request. `DamageDivisionSpec` reads the amount again when the caster announces the division, before mana abilities and payment (CR 107.1b, 601.2c–d). Resolution uses the assigned shares together, skipping illegal targets. Copies and redirects retain the shares in their original target positions (CR 115.7f, 120.4, 608.2b, 707.10).

A spell that names exactly X targets uses `TargetSpec.ExactlyX()` for the slot. The cast caps the X choice by the number of distinct legal candidates and freezes both target bounds before collecting the picks (CR 115.3, 601.2b–c). X = 0 leaves the slot empty without asking for targets. Copies retain the frozen count when choosing new targets (CR 707.10c). The resolver rechecks each chosen target and applies the instruction to the legal ones together (CR 608.2b, 701.8a).

A self-reduction reads the cast face and multiplies its printed generic amount by a `CostAmount`. Scoped zone counts can check a threshold, presence, or absence on an individual opponent's board. Distinct type masks collapse duplicates for domain and graveyard counts. The quote reuses equal reads within the calculation (CR 601.2f) and rereads the current position for the next offer.

`CostModifierFamily` reads and renders complete generic reduction clauses for spells the source's controller casts. The filter reads the proposed spell's types, subtypes, colors and creature power, including the selected face (CR 109.5, 601.2a, 716.3b). A union applies the printed amount once. Separate occurrences each contribute to the total (CR 601.2f).

The power read for a proposed creature spell uses the initial 2/2 for a face-down cast and the announced face's own characteristics otherwise. A characteristic-defining ability reads the caster and excludes the proposed spell from its origin-zone counts, including during an offer that has made no zone move (CR 208.2a, 601.2a, 604.3, 708.2).

A reduction that reads its source's state stays a `CostModifierDef`. "Spells you cast of the chosen type" is the linked pair of an `AsEntersChoiceDef` for a card type and the `ChosenType` filter, which reads the choice on the source object at each quote (CR 607.2d, 614.12). A reduction printed under a Class level bar is added with its section's `SectionGate`, so the permanent has it only at that level (CR 717.2a).

A battlefield modifier can read the turn's cast history with `CostAmount.SpellsCast`. A spell's own adjustment uses the same `QuantityDef` and `ConditionDef` that an instruction reads in a game. It reads the board and turn history when quoted and leaves the proposed spell out of its old zone (CR 601.2a, 601.2f). The cast counts once it is complete, including if it is later countered. A copy placed on the stack does not count (CR 601.2i, 707.10). The quote fixes the total before mana abilities pay it (CR 601.2g). A colored reduction takes its color first and then generic mana (CR 118.7).

"Each card you've cycled or discarded this turn" reads the turn’s discard count. A discard is made only by `Fx.DiscardCard` (`DiscardChoice` asks which card; `DiscardChoice.Together` takes cards there is no choice about), and the turn counts its `DiscardedEvent`, wherever the card went (CR 701.9a, 702.29a, 702.35a). Code that moves a hand card to a graveyard itself is not counted; `DiscardChoiceGuardTests` keeps such sites from rising. The cards discarded in one `ZoneService` simultaneous scope (one instruction, the cleanup step's excess, "each player discards") share one `SimultaneousDiscards` (`DiscardedEvent.Together`), complete before the first is announced. `TriggerDef.PlayerDiscards` watches the actual discard batch for you, an opponent or any player. Each matching player supplies one firing with their own count (CR 603.2c, 603.10). The separate "one or more players" wording fires once for the whole batch.

A "those cards" effect reads `rc.TriggeringObjects`, which `YouDiscardOneOrMore` records once per firing with the object identities the discard made. Conspiracy Theorist offers only the named nonland cards that are still the same objects in the graveyard (CR 400.7, 608.2h).

A per-card "whenever you discard a card" or "an opponent discards a card" uses `Triggers.YouDiscard` or `Triggers.AnOpponentDiscards`; "that card" is `rc.TriggeringObject`, and an effect that takes it from the graveyard checks `rc.TriggeringCardHasStayedIn`, since a card madness or a replacement sent elsewhere is not there (CR 400.7, 702.35a). `DiscardTriggerGuardTests` refuses a hand-to-graveyard predicate.

Madness and mayhem are printed alternative costs on `DiscardCastDef` (CR 118.9, 702.35, 702.187). The discard starts as a move from hand to graveyard. Madness competes with other replacements for that move (CR 616.1). Applying madness sends the card to exile and queues the owner's trigger. As the trigger resolves, the owner may cast that exile object for the madness cost. The card goes to the graveyard if the owner declines or cannot cast it. This trigger can open priority during cleanup (CR 514.3a). A discard trigger can still find the public object the resolved madness ability moved (CR 400.7k).

Mayhem records the turn on the graveyard object created by the discard. The priority offer reads that object and quotes its alternative cost for the rest of the turn. The usual timing rules apply, and a card that leaves the graveyard loses the permission (CR 400.7).

Filtered discard and sacrifice use the same selection in activation, additional casting, ward, and payments during resolution. An object filter sees the payer and the source, with the card's own characteristics in hand and its effective characteristics on the battlefield (CR 118.3, 701.9, 701.21). A selection may have a count, distinct slots with separate filters, and requirements on the group's names or total power. The planner reserves distinct objects across parts of the total, including mana abilities that fund it. A sequential prompt offers only objects that leave a legal way to finish the payment. The payer alone sees the hand choices. Payment rechecks the chosen object references and moves the group together. Sacrifice eligibility goes through `SacrificeChoice.CanSacrifice`.

A resolving sacrifice offer tests the battlefield when the ability resolves (CR 118.3, 118.12a). A named source must still be the same game object. A price that specifies a total power uses the creatures' current power, including that of a qualifying source, and each picker choice must leave enough available power to finish. All paid objects are captured before the batch moves. A replacement can change the move's result and destination while the committed payment still buys the printed continuation (CR 118.11, 400.7, 608.2h).

An activated ability that puts a fixed number of named counters on one permanent uses the usual announced target and the shared counter placement. Losing the required type or returning as a new object makes the target illegal. A legal recipient takes the full amount in one event, so each replacement can apply once to that amount (CR 400.7, 608.2b, 614.16, 616.1). The counter word comes from `CounterWords`.

An activated ability pays all of its costs as it is activated (CR 602.2b applying 601.2h) and resolves on its own (CR 113.7a): what it does as it resolves never repeats a cost. The source may have come back as a new object (CR 400.7), may be under another player's control (CR 109.5), and a copy of the ability pays nothing (CR 707.10), so an effect reads "you" with `ResolutionContext.YouOf`, and a cost that moved the source is not moved again by a zone check or an incarnation check. `Definitions/Frames/ArtifactSacrificeDraw.cs` builds the fixed draw after any printed mana and tap costs and the sacrifice of that exact source. The ability draws for its controller when it resolves, and countering it leaves the costs paid (CR 109.5, 118.12, 121.1).

A triggered ability that offers a sacrifice on resolution asks through the shared payment path. On payment, joined instructions run in printed order (CR 118.12, 608.2c). An instruction that draws and then modifies a group fixes the group after the draw, even when the draw cannot occur. Subtype-only groups include the permanents with either named subtype and grant the bonus once per object (CR 109.2, 611.2c).

A permanent with the Treasure subtype can pay a printed “Sacrifice a Treasure” cost (CR 205.3g, 701.21a). The activation uses the payer's current control and the permanent's effective subtype. Once the ability resolves, the existing exile-play permission lets its controller play that exiled object at ordinary timing and cost until cleanup (CR 305.2, 400.7, 514.2, 611.2a).

An activated instruction to copy the next instant or sorcery uses the same delayed trigger as the spell
instruction (CR 603.7, 707.10c). The activation pays through its cost rows, then resolution registers the
trigger for the activation's controller. The first qualifying cast after registration consumes it. Any unused
registration expires at cleanup (CR 514.2). A copied activation can register its own trigger through the same
resolution path (CR 707.10).

A fixed marker placed on the source as an activation cost binds to `AddCounterCost` on that permanent. The offer checks prohibitions for the payer, kind and amount. Payment places the markers in one event through `CountersService` with `ByEffect` false. A replacement may change the amount to zero and still pay the cost (CR 118.3, 118.11, 614.16). The simple activation family admits the placement alongside {T} and optional fixed mana for draw and scry.

Each occurrence in the locked total has its own nomination, even when two occurrences share a cost definition. Mana abilities use their own objects at CR 601.2g. The payer chooses the remaining objects at CR 601.2h. After each mana ability resolves, the remaining mana sources must still be the same objects (CR 400.7, 605.3a). A tapped mana source can still be sacrificed, and cannot pay a second tap. The return-a-permanent and discard-X costs use the same reservations. An announced X fixes the discard count. When the choice of cards defines X, the caster may choose any subset left after the required payments.

The payment receipt records each object-selection part and the selected objects' references and pre-move characteristics (CR 118.11, 608.2h). The casting and activation pipelines attach the receipt's object records to the spell or ability after the full payment. Stack copies carry those records. Effects that request a payment during resolution can read the same records from the receipt.

A cost that taps chosen permanents (`TapUntappedPermanentsCost`) records them too, under the `Tap` action, so a reader of sacrificed or discarded objects never sees them. Station (CR 702.184a, `Keywords/Station.cs`, `WithStation`) is the one that reads it: `QuantityDef.TappedCreaturePower` takes the tapped creature's power as the ability resolves, or its last known power if it is gone (CR 608.2h, 113.7a); a negative power, or a permanent that is no longer a creature (CR 208.3), puts no counters (CR 107.1b).

`QuantityDef.SacrificedPower` reads that entry's saved power for Greater Good. The ordered draw and discard are separate instructions (CR 608.2c). A nonpositive power draws no cards (CR 107.1b), and the controller still discards three or their entire hand if it has fewer cards (CR 609.3).

Where a spell may be cast from is judged at 601.2a by `Game/Casting/CastFrom.cs` and nowhere else (CR 601.3, #5142): the caster's own hand, or else a permission (`PlayPermissions.Casts`) or the card's own flashback or escape, at the price it names. An alternative cost is a price, not a permission, so do not rely on its `CanCastFor` for the zone. A new way to cast from outside the hand is added to `PlayPermissions`, which the offer and the judge both read. A permission that names no price casts the card as from the hand, faces included (an adventure, a split card's half, a modal double-faced card's back spell face; #5284); its characteristic filter is judged against the face being cast (CR 601.3e: `CastFaces.AnyFaceMeets` for the offer, only the face read as cast for `CastFrom` and `CastCosts`, `PlayPermissions.Casts(..., asCast: true)`), and fuse stays with the hand (CR 702.102a). A cast an effect makes while it resolves (CR 608.2g) is the same cast, by the same dispatcher and stages (#5211): the effect says so with an `EffectCast` (never inferred from how it is paid), which waives the card's timing and `CastFrom`'s permission, and may say "without paying its mana cost" (CR 118.9a: no other alternative cost; the choice of face and the additional costs stay). Effects call `GameContext.CastWhileResolving` after `WhyNotCastWhileResolving` ("copy it, you may cast the copy", CR 707.12, is `Primitives/CardCopies`; `CastPermissionGuardTests` fails on a new maker of an `EffectCast`). `Game/Casting/ResolvingCasts` asks the player which way, from the list the priority offer reads (`Game/Offering/CastOptions`): add a way to cast there, once, and both have it. A cost reduction of coloured mana is `CostReductionAbility.Color` (CR 118.7).

For split spell cards, `SplitCards` indexes the embedded faces and the printed fuse and aftermath keywords. These descriptors supply the names and costs for Rule 709. Generated spell pairs carry a definition for each face. A pair with fuse carries one keyword on its definition and uses the same cast pipeline as the legacy pair (Rule 702.102a). The fused spell announces each half's targets before payment and resolves left to right (Rules 702.102c and 702.102d). A spell program holds both face definitions so games and rules copies can rebind both halves. Aftermath needs its own zone permission and leave-stack handling (Rule 702.127a). Room doors use their face definitions (Rule 709.5).

`EffectDef.CastFromHandForFree` offers the controller one cast from their current hand during resolution (CR 608.2g). When it follows a draw instruction, the offer includes the drawn cards and stays private to that player. The cast pipeline checks the proposed spell face or the combined mana value of a fused spell (CR 202.3, 601.3e, 702.102). It still requires any additional costs and cost increases.

A lesser shared-type cast uses the triggering spell's announced mana value and card types, including kindred. Both are held in the firing, so a copied trigger or a trigger whose spell has left still has the same comparison (CR 202.3e, 205.2a, 608.2h, 709.3a). The cast pipeline checks each way from hand before offering it. The fallback runs if no cast completes. A later counter leaves that outcome intact (CR 601.2i).

`ResolvingCastOffer` handles one optional cast from a scoped library look or reveal, a face-up exile object, or the caster's hand. The containing instruction opens the look or reveal scope and moves the remaining cards. The offer keeps the original object references. `ResolvingCasts` checks the allowed types and the strict or inclusive mana value bound on the same proposed face, with zero for X in a free cast (CR 107.3b, 202.3, 400.7, 601.3e, 608.2g). The library card is held by the proposal through payment. It becomes public at the committed move to the stack. A private proposal is visible only to its caster and reversing it publishes no card identity (CR 401.2, 701.20e, 734.1).

`EffectDef.MayPutFromHand` is the one typed node for "you may put a (kind of card) from your hand onto the battlefield" while an ability resolves. The kind is a `CostSpellFilter` read from the card in the hand (`PermanentCard` for "a permanent card"), and the optional mana value bound is a `QuantityDef` read once as the instruction begins; a bound of 0 offers cards of mana value 0, lands included (CR 202.3). The card is put, not cast or played. A line that says more about the entry (how it enters, what it was put with, how many) adds a field to this node, never a second node. `MaximumCount` ("... for each") asks for any number up to the count, read once, in one `ChooseSome` pick from the hand, and puts them all onto the battlefield at the same time; it offers no card whose entry is prohibited, asks nothing for a count of 0 or an empty pool, and combines with neither `StampsEntry` nor `EntersTappedAndAttacking`. Both bots answer it with `HandEntryPolicy`: the highest mana values first, as many as allowed. `StampsEntry` records the ability (its source object and copy effect) on the entry's `CardMovedEvent`, for "... if it wasn't put onto the battlefield with this ability" (`TriggerDef.ObjectEnters.NotPutWithThisAbility`): the fact belongs to the one entry and is on no card. `EntersTappedAndAttacking` puts the card through `EntersAttacking.PutAsync` (CR 508.4): its controller chooses what it attacks, it was never declared, and with no combat it enters tapped only. A condition that asks the attack declaration (`ConditionDef.AsksTheAttack`, pack tactics) is read on an attack trigger only.

**Rebound** (CR 702.88) is read as a whole line of an instant or sorcery. A generated definition installs the typed marker read at resolution. Rebound competes with buyback and other effects replacing a hand-cast spell's move from the stack to the graveyard (CR 616.1). A move to exile that commits through rebound registers a one-shot typed delayed ability for the spell controller's next upkeep. It keeps the exact new exile object (CR 400.7, 603.7c) and uses the ordinary resolving cast offer and pipeline (CR 608.2g).

**Harmonize** (CR 702.180, #6835 follow-on): a graveyard alternative cost (`HarmonizeAlternativeCost`) with one optional creature tap (`HarmonizeTapCost`, `IReducesTotalCost`) that reduces generic mana by the creature's power, read as the cost is determined. `Game/Casting/HarmonizeChoice` asks for the creature at 601.2b and offers only creatures that leave the cost payable; the tapped creature is withheld from the mana search. The X asked after it reads the costs announced so far (`CastInProgress.Additional`), in the X prompt and in both bots. The card is exiled on every exit from the stack (`ExileWhenLeavesStack`), so an effect that takes a spell off the stack does so through `SpellStackExit` (`Return` for a bounce).

A play permission supplies a source zone and may supply a price (CR 601.3, 118.9). A price of its own, such as a free exile cast or the life paid for a library-top cast, replaces the mana cost and excludes other alternative costs (CR 118.9a). A permission without a price lets the caster choose any of the card's costs legal in that zone. An additional cost, such as life or a land discarded for a graveyard cast, is paid with the chosen price. "Mana of any type can be spent" goes with the permission and leaves the cost as it is (CR 118.14). The offer's label names the source zone before a cost told in words. Once-per-turn use is recorded when the cast commits. A spell with no mana cost can be cast only for an alternative cost (CR 118.6, 118.6a).

An attack trigger that exiles the top X cards using the number of opponents attacked reads the controller's turn history as it resolves (CR 508.6, 608.2h, 800.4i). `ExilePlayPermission.GrantUntil` keeps the play window on each exiled object through that player's next actual turn. The holder's snapshot describes the window and both bots use it to break ties between legal plays. An exiled land uses the normal timing and land allowance, and a spell goes through the normal cast offer and payment (CR 305.2, 400.7, 601.3, 611.2a).

A flashback or escape an effect gives a card keeps no price: the card holds the grant (`RuntimeFlashbackChargesItsManaCost`, `RuntimeFreeFlashback`, `RuntimeEscapeExileCount`) and its cost is read from the spell being cast, a split half, an Adventure or a back face included (CR 709.3, 712.6, 716.3a). `CastOptions.Granted` is the one list of those casts, read by the offer and by the bot's probes; a face's cost (`SplitCardCastCost`, `AdventureAlternativeCost`, `RoomDoorCastCost`) carries the ability as its `PermissionCost`, so anything that asks what kind of cost a cast pays reads `PermissionCost`. A flashback casts only an instant or sorcery spell (CR 702.34a) and fuse stays with the hand. Temporary grants are kept on the card and priced when it is cast.

A resolving group flashback instruction reads the controller's graveyard once (CR 611.2c). Each qualifying object gets its price for the current cleanup interval, so moving it ends the grant and copying the game carries its current expiry (CR 400.7, 514.2). Cleanup advances that interval after the active player's discard. The bot can dry-run a prospective grant with the cast stages and check that it has mana for both casts.

A spell that offers a sacrifice on resolution uses the same `MayPay` and `ResolutionPayment` as a trigger (CR 118.12, 608.2c). A return of all other matching cards reads its controller's graveyard once, omits the resulting object identified by the payment receipt, and passes the remaining cards to one awaited zone move (CR 400.7j, 603.6a). Both bots use the same valuation for the cast and the offer.

`MayPay` selects its paid or unpaid instruction from the resolution payment receipt (CR 118.11–12a). A fixed payment to keep a permanent uses the normal mana prompt. Only the current incarnation of the source can be sacrificed, and only by the ability's controller (CR 400.7, 701.21a). Echo records when the permanent came under its controller's control in actual upkeeps, including after a control change. Each firing keeps its qualifying upkeep through resolution (CR 603.4, 702.30a).

A player named to sacrifice "of their choice" is one instruction, `PlayerSacrifices`: who (each player, each opponent, each other player, a target, or a player the ability's event names), the kind of permanent (read by `SacrificeNounWords`), a count, and a second kind where the card names two. Every named player chooses in turn order starting with the active player, knowing the earlier choices, and the permanents are sacrificed together (CR 101.4, 701.21a). A player with fewer than the count gives what they have, and one with none gives nothing while the rest of the spell or ability still happens (CR 608.2c). Both bots value it with `SacrificeWorth`: each player gives what is least worth to them, so `HoldLosingSacrifice` waits while a token stands in front of a good creature.

A static flashback grant registers with its battlefield ability. The continuous-effects service indexes the effective providers by their current controllers and refreshes that index when the board generation changes (CR 109.5, 611.3a, 613.1f). The offer and the cast both read this index and the selected spell face (CR 601.3e). Printed, temporary and static flashback offers carry their own cost origins even when the mana amounts match. The cast keeps the chosen flashback's exile replacement after its source leaves (CR 702.34a).

"You may play that card" from exile (#5890) is one grant, `ExilePlayPermission.Grant` (`GrantUntil` with its duration): a spell is cast for a price the permission names or any of its otherwise legal costs. A land face of a modal double-faced card can be played under that permission (CR 712.9), in a main phase of its player's own turn with the stack empty and with the turn's land drop (CR 116.2a, 305.1, 305.2); the offer to a client and to a bot is `PlayPermissions.Lands`. A "you may cast" line is the cast half alone. The permission belongs to the player it was given to, whoever controls its source after (CR 109.5, 113.7a), and to the exiled object, so it ends when the card leaves exile (CR 400.7). Its duration is a value of `ExilePlayExpiry`, kept by `ScheduleRevocation` alone and carried into a copy of the game with the other registrations: `EndOfTurn` ("this turn", "until end of turn"; CR 514.2), `EndOfYourNextTurn` (CR 514.2), `UntilYourNextEndStep` (the first End step of the player's that begins after the grant; CR 513.1). A card never counts steps for it, and ends it only by the action `Grant` returned, which takes both halves from that object and player alone. `ExilePlayGrantGuardTests` fails a file that grants the cast half alone for a printed "play" line.

"At the beginning of your next end step, ... for each of those cards that are still exiled" is a follow-up of the same effect, `ExileTopForPlay.StillExiled` (`StillExiledDef`, one leaf now: damage to each opponent per card). After the move it registers one delayed ability, `TriggerProgram.YourNextEndStepStillExiledProgram`, that names the exact objects in exile (CR 603.7c, 400.7), fires only at a step of its own controller (`DelayedObjectProgram.ControllersStepOnly`; CR 603.7e) and counts `About.StillThere` in exile as it resolves (CR 608.2h). A copy of the game maps the objects with the ability. A new act on those cards is a new leaf, not a second tracker.

`EffectDef.ExileTopForPlay` applies that permission to the cards it exiles from the resolving ability's controller's library. Its `Expiry` defaults to this turn. For `EndOfYourNextTurn`, the permission ends in the cleanup of the controller's first turn that begins after the grant (CR 109.5, 514.2).

`ExileTopForPlayFamily` reads the one- and two-card wording for each of those durations. The `upkeep-exile-play` proof covers the unconditional upkeep trigger that exiles one card and allows its controller to play it that turn, as printed on Count on Luck.

Which costs a cast may be announced with is judged at 601.2b by `Game/Casting/CastCosts.cs` and nowhere else (CR 118.8, 118.9, #5147): the alternative cost is one the card has or a permission names, at that price; a proposed additional cost is an optional one the card has; and a cost the way of casting requires (a flashback's sacrifice) is added there, never by the offer. A cost kind it does not name is refused, so a new way to pay is added there, read from the card or the game and never from the proposed cost object.

A keyword's alternative price is a row of the one table in `Costs/TurnCastPrice.cs`, with what it brings to the permanent: haste, the draw when it dies, what happens at the next end step, the hand-only zone of warp and the pitched card (CR 702.74, 702.109, 702.152, 702.185). A generated line uses `AlternativeCastPriceDef`; a card with its own factory has the price read from the printed line. The permanent keeps which price was paid (`Permanent.PricePaid`). A copy of the spell keeps it too (CR 707.10), and `PaidCostsReachACopyGuardTests` fails a fact about a paid cost that a copy neither carries nor lists as staying behind. The offer retains its price ID through replay. An evoke offer names the card that pays it. Exiling that card uses the usual zone move, and the resulting permanent's sacrifice trigger joins its other entry triggers for its controller to order (CR 601.2h, 603.3b). A `CastWayDef` restricted to the graveyard adds its typed price only on that way to cast (CR 601.3, 118.8).

A permission may add a cost (`ZonePlayPermission.AdditionalCost`, CR 118.8): retrace is `ZonePlayPermission.Retrace`, a graveyard permission that costs a land card (CR 702.81a), and `CastCosts` adds it. An emblem (CR 114) has no permanent to carry what it does: `Emblem.Grant` gives the permanents its controller has an ability (a layer 6 effect with no anchor, the same `GrantedAbility` a static grant uses) and `Emblem.Permit` a standing permission; both end when its owner leaves (CR 800.4a). `EmblemsAreNotEmptyGuardTests` fails on an emblem with no ability or effect.

Primeval Bounty uses the caster and committed spell characteristics for its creature and noncreature cast triggers (CR 601.2i, 603.3a). The resulting ability resolves ahead of the triggering spell and can still resolve if that spell is countered. Its counter trigger chooses a controlled creature as it goes on the stack and rechecks that target at resolution (CR 603.3d, 608.2b). The separate landfall trigger gains 3 life for each land that enters under that controller's control (CR 603.2c, 603.6a).

A cast trigger for a spell with one or more targets captures the number of announced occurrences. Separate clauses or chosen modes can each count the same object, and an empty optional clause adds zero (CR 115.3, 115.9a, 601.2c, 700.2). The count belongs to the firing and survives changes to the spell or the legality of its targets. Each cast trigger frame supplies one event amount, determined by its trigger definition (CR 603.2, 707.10, 707.12).

**Behold (CR 701.4, 701.20).** An ordinary single-object behold uses the same eligibility and commit rules as a printed cast cost and in `Behold.MayAsync` during resolution. The payer chooses a qualifying permanent they control or a qualifying card in hand. The result records its object incarnation, origin and qualification at payment. A hand choice uses the existing reveal event and stays visible for the relevant resolving instruction or through the cast's stack entry. An object that leaves its zone cannot satisfy the old choice or inherit its reveal.

### Spells that ask when you cast them

At CR 601.2i the cast stamp records the caster and whether they were the active player in a main phase.
An added main phase is still a main phase (CR 505.1a). The stack may already hold an object.
`IfCastDuringOwnMain` reads that spell's cast when resolving and compares the caster with its resolving controller
(CR 109.5, 608.2c). A direct stack copy never meets the condition (CR 707.10). A copy cast through the usual stages can
meet it (CR 707.12). The branch shares the spell's announced targets, which are chosen and rechecked by the usual rules.

Return to Dust announces one required target and one optional target linked by a distinctness rule (CR 115.3, 115.7, 601.2c).
The cast stamp gates the resolution choice to exile the second target. The first exile is its own event, followed by the optional
second exile if that target survives the legality check. Copies retain their target count and have no cast stamp (CR 608.2b–d,
707.10). Relic Crush uses the same distinct target slots and destroys the legal picks in one simultaneous event (CR 701.8a).

### Adventures and Omens (CR 716, 721)

A card carries its inset as `Card.AdventureSpec`, cast through `AdventureAlternativeCost`. A card built from a
definition of the Adventure layout gets the spec from its second face (`AdventureSpec.Of`) when that face has a
`SpellDef`; the spell program, copies and forks rebind the face. `InsetKind` decides what resolution does: an
Adventure is exiled and its caster may play it from there (a land front is played, CR 305.9); an Omen is shuffled
into its owner's library. A countered or fizzled inset goes to the graveyard, and a copy moves no card. A land
with an inset is cast as that inset from the hand, or from the top of a library when a permission covers the
spell (CR 716.3), and only played as itself.

A spell's own timing is judged by `Rules/TimingRules` alone (CR 117.1a), for the card read as the face cast
(`Card.ReadAsFace`, or the face on the spell): its types, the permissions that cover that spell, and Flash. A face
other than the front has its own Flash only (`SpellFace.HasFlash`), never the front's (CR 709.3a, 716.3b). No
alternative cost judges timing. A modal double-faced card's back spell face is built by a factory and declares no
flash of its own.

### Copying a triggered ability on the stack

A copier offers the exact announced entry of a card-backed trigger whose typed program can rebuild it (CR 603.3, 707.10). The live copy and a game fork rebuild through that program and import the same stamped occurrence. The copy gets a fresh identity and controller, retains the event and announced choices, and can change targets when the copying effect allows it (CR 707.10b–c). Choices and intervening conditions at resolution are checked for each entry (CR 603.4–5). Only actual firings count toward Saga and Siege state-based actions (CR 704.5s, 704.5v, 715.4).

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
The trigger product reads this condition for the source's own entry when one fixed mana kicker is printed on that face. A token made by the instruction cannot meet that condition (CR 707.2), so the shared copy instruction can run without triggering itself.

### Reading one instruction in several hosts

A shared instruction extends `TriggerInstructionRow` in `CardText/Families/TriggeredRows/`. Give the row an
`InstructionExposure` with its effect type, supported hosts and printed prefix or suffix. `InstructionRows` indexes the
discovered rows. Reuse the effect's reader and renderer and describe which records and target layouts the games cover.

The keyword-action instruction discovers one case per typed action. A case supplies its printed words, host and
subject requirements, rendering, and resolution. The record stores the action's own arguments separately from its
subject and quantity. An optional number in a suffix is indexed without assuming what name comes before it. Keep the
historical keyword-action citations where their existing line proofs apply.

The tap, untap and owner-hand return instructions follow the source's battlefield incarnation
(CR 400.3, 400.7, 701.26). A named source in an intervening entry-history or counter condition can
supply “it” to the instruction. The condition is checked at firing and resolution (CR 603.4).
Returning a source or untapping it can cost life, alone or with mana (CR 119.4, 602.2b).

The host reads the costs, timing or event and supplies the resulting context. A spell offers its identity as a damage source.
An activation can offer the original permanent unless its cost necessarily removes it. A trigger offers the facts established
by its event. A targeted instruction must also match the number and kind of announced targets. An unsupported combination
leaves the text unclaimed, and the generator names the printed line. The established spell and activation owners keep their
existing claims. Joining an exposed instruction to others in one paragraph has its own admission and games.

Taking a card from the top of your library uses the same instruction under all three hosts. A private look offers the
controller the entire prefix and enables only cards of the printed kinds. Declining still disposes of the rest.
Only a selected card is revealed from a private look. A public reveal shows the prefix once and sends the rest
through the ordinary graveyard move path (CR 401.4, 608.2c–d, 609.3, 701.20). The existing library pick and order
prompts carry these choices.

Set the row's `JoinedHosts` and `MatchesJoined` for the independent forms that have games in each host.
Use `ReadJoined` and `TakesJoined` only when the joined words or target layout need a separate entry to the same reader.
`JoinedInstructionSteps` uses `OrderedSteps` for printed order and checks the whole frame's offers and target before admission.

Use `InstructionGame` for an observation independent of the parser. Supply a `TriggerInstructionGame` and the spell or
activation proof for each exposed host. Add a game when the frame changes what the instruction can see. For instance, prove
that a chosen sacrifice can make the regeneration target illegal, and that a source can still deal damage after it leaves
(CR 113.7a, 400.7, 608.2b, 608.2h). The games exercise the same record independently at two and four seats.

In an ordered instruction, a tap, untap, fixed counter placement or turn change can establish one permanent for
“it” or “that creature” (CR 608.2c). A rider keeps the earlier target slot or the same source object. It does not
declare a target or depend on whether the earlier action changed the permanent. Target legality is checked as the
ability resolves and an empty optional slot changes nothing (CR 400.7, 608.2b, 701.26). Unrelated draws and life
changes preserve the binding when they name no other recipient. Outside such a continuation, the event or activation
costs still determine whether “it” refers to the source (CR 201.5).

To add an instruction, for example "mill N cards":

1. Find who reads the words in each host today: `SimpleInstructionRows` for an activation, `SpellInstructionRow` and the
   other `SpellLineFamily` classes for a spell, `TriggerProduct.Instructions` for a trigger. An earlier owner answers first
   and keeps its citations, so expose only the hosts that nobody reads.
2. `CardText/Families/TriggeredRows/<Name>Row.cs` is the only reader file. Set `Id`, `Exposure`, `Records` and `Matches`.
   Override `ReadExposed` when the grammar reads the words: `session.Read<EffectDef.Mill>(NodeKind.Effect, phrase with
   { AsStep = true, Text = SliceInfo.Lower(phrase.Text) })`. The inherited one calls `Read`, which answers null for such a
   row. A target also needs `Takes` and `TargetSlot`. An instruction that changes or names an object needs `Needs`.
3. `Majik.Core.Api.Tests/Families/InstructionGames.cs`: accept the printed words in `InstructionGame.Read` and observe the
   outcome in `Watch`, for every seat, from the words alone.
4. One game for each exposed host. Trigger: `Families/TriggeredRows/<Name>InstructionGame.cs`. Spell: a `BoardSpellGame`
   and its six cells in `InstructionRowProofTests`. Activation: its six cells in `SimpleActivationProofTests` and
   `SharedInstructionInAGameTests`, and a changed number or recipient in `SimpleActivationProof.ParameterMutations`.
   Until they exist `FamilyProofGuardTests` names the host, the row and the missing scenario.
5. Bots: `HasInstructionValue` with `InstructionValue` or `InstructionTargetValue` on the effect record, worked out in
   `Players/Agents/<Name>Worth.cs`. Without them the activation is judged by its costs and printed words as before.
6. Compare the claims of the whole pool with `main`: none lost, none changed. Then
   [release the cards that are whole](card-data.md#releasable-cards).

An instant or sorcery that reads differently when kicked holds that reading as a second whole spell, `SpellDef.Kicked`, with its own targets and effect. `SpellDefinition.AsAnnounced` chooses between the two from the announced costs, before modes and targets, and is the only place that does (CR 601.2b, 601.2c, 702.33g): the cast, its dry run, a bound `SpellProgram` (a copy, a fork, a saved game) and the bot's offer ask it, and nothing asks again as the spell resolves. Another choice made at announcement that rewrites the spell (a second kicker, bargain, a promised gift, cleave, overload) extends that one method and replaces `Kicked` with a list of spells keyed by the choice; it does not add a second field beside it. A choice that only counts (multikicker) is a quantity of the effect, and a permanent's kick is a condition on the object it becomes.

A shortened “instead” clause inherits the first instruction's recipient or token description. `KickedSpellRow` uses the shared instruction readers to check the expanded wording and target list, then supplies the replacing spell to the same announcement path. The bot reads the chosen effect from its target request, including on a copy. For conditions first known during resolution, `EffectDef.InsteadIf` checks the game state when the instruction is reached (CR 608.2c, 608.2h).

A spell that divides a fixed amount among any number of targets declares its own optional damage-target slot. The cast records one positive share per chosen target, summing to the printed total (CR 601.2c–d). An empty slot needs no division prompt. The spell deals all surviving shares in one damage event. The share of an illegal target is lost, and a copy's new target inherits the share of the position it replaces (CR 120.4, 608.2b, 707.10c).

Damage and shields are divided by one announcement (`DividedAmongTargets`): one slot, one check and one prompt. A divided shield marks its `DamageDivisionSpec` as preventing, so the prompt says "prevent" and a bot splits it by what each share saves. Each share is its own shield, used point by point until the turn ends (CR 615.7).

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

Kicker adds the selected prices to the underlying cast, including a cast for
an alternative cost or without paying its mana cost (CR 118.9d, 702.33).
Each of two linked prices can be chosen separately or together. Multikicker
uses the number prompt to announce how many times to pay its price. The
chosen prices and counts appear in the public stack and cast event
`KickerAnnouncement` field. The payment uses one total (CR 601.2b–h). A spell copy keeps the announced
counts, and a resolving permanent uses them for its linked entry effects
(CR 400.7d, 702.33e–f, 707.10).

Squad announces one count per printed instance (CR 601.2b, 702.157b). The
number prompt checks the whole tentative bill, including earlier choices,
before the cast locks its total (CR 601.2f). A fixed positive mana price
gives an increasing bill, so the range is found by bracketing and bisecting
the payable counts with the regular payment search. One search that stops
at its limit ends the searching: a bot keeps the largest number it proved,
and a person, who can pay by hand, is offered no more than the mana and
other payments the board could give. Squad payments add
their mana before global adjustments and work alongside convoke, improvise
and alternative or free casts (CR 118.9d, 702.51a, 702.126a).

Only the committed spell records the paid counts. A resolving permanent
spell or spell copy takes those counts onto the battlefield (CR 400.7d,
707.10). The linked entry trigger reads its own count from the entering
object. If that object has left, the trigger reads its departed cast record
and last known copiable values (CR 608.2h, 702.157b). It creates a single
batch of full copies, so token replacements see the whole count and the
tokens enter together (CR 701.7, 707.2). A copy of a permanent or a card
that has left and returned has a new cast history (CR 400.7, 707.2).

A printed “This spell can't be countered” paragraph is a static ability of
the selected spell face (CR 113.6g, 701.6a). Cast-time spell templates account
for the resolution instructions separately. A rules copy retains the
printed protection (CR 707.10). A grant consumed by the next successful cast
or paid for during casting applies only to the original spell.

"[Creature] spells [you control] can't be countered" on a permanent is not written on a spell. It is the
permanent's `SpellsCannotBeCounteredAbility`, and `CounterRules.CanBeCountered` (the one judge) asks the
battlefield as something would counter (CR 604.1, 611.3a): the source may arrive after the spell, leave,
change controller or lose its abilities. A definition states both forms: the spell's own line is the
`Uncounterable` marker, and the permanent's line is a `SpellsCannotBeCounteredDef` (a spell filter that reads the
spell alone, and whose spells).

A modal spell declares its minimum and maximum in `EffectDef.Modal`. For "choose one or more,"
the maximum is the number of printed modes. Before payment, `AnnounceChoices` refuses casts
with too few modes whose targets can be chosen. The existing mode prompt carries the printed
bounds and each unavailable mode's reason (CR 601.2b–c, 700.2a). The bots use `ModeJudge` for
both the cast and the answer, scoring the full choice and counting a permanent reached by
multiple removal modes once.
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
and returns them in printed order (CR 608.2c). The spell program retains the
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

A proposed commander spell contributes its current spell mana value during payment (CR 601.2a–b, 202.3e, 903.3e). The cast proposal supplies the designated object and announced X while its physical zone move is pending. A reversed cast restores the card's contribution from its original zone (CR 734.1).

A cast trigger's "if mana from a Treasure was spent to cast it" is `ConditionDef.TreasureManaSpentOnTriggeringSpell`, and "that spell's mana value" is `QuantityDef.TriggeringSpellManaValue`. The firing fixes whether the spell's `ManaSpent` holds a Treasure unit as it triggers and reads the same answer as it resolves (CR 601.2h, 603.4); the value is the announced mana value below, never the mana paid (CR 608.2h). Both are shared definitions: Alchemist's Talent's level 3 uses them, and a later reader of the same words (Mastermind Plum and Smaug share the condition) uses them too.

"Treasures you control have "{T}, Sacrifice this artifact: Add two mana of any one color."" (Alchemist's Talent's level 2, Goldspan Dragon) is `StaticTapManaGrant.TwoOfAnyColorForTreasures`: a grant of a `TapManaDef` with `SacrificeSelf` (CR 605.1a, 611.3a, 613.1f). Each Treasure its controller controls has that ability beside its printed one, so the two never multiply, and two grantors give two abilities. A static ability in a section of a Class may register a continuous effect only when the effect depends on the section's marker (`WhileOnBattlefield`, `inASection`), which is what closes it below the level (CR 717.2a).

Typed spell-cast triggers keep the announced mana value from `SpellCastEvent` in each firing (CR 202.3, 601.2i, 603.2). The value includes the announced face and each X. It survives the spell leaving the stack, later casts of the same card, and simulation copies. The cast-specific read distinguishes a zero mana value from a firing for another event. A controller cast trigger can listen from any legal origin, or use `SpellCastFromHand` when its frame requires a hand cast. The `cast-mana-value-bounce` trigger partition pairs that unfiltered cast with an optional opposing nonland permanent target capped at the value, returned to its owner's hand (CR 400.3, 608.2b).

An ordinal cast trigger counts the named caster's spells since the turn began (CR 601.2i, 603.2). The existing turn ledgers count all spells, noncreature spells, or instants and sorceries using their characteristics as cast. The cast event is recorded before the trigger manager reads it. The current spell must match the filter and bring the count to the exact ordinal. A copied spell put directly onto the stack is not a cast (CR 707.10).

A target bounded by that value compares the permanent's current mana value with the firing's captured value (CR 202.3, 603.3d, 608.2b). Mode availability, the target prompt, retargeting and resolution make the same comparison. A permanent that changes type, control or mana value is checked again against the announced requirement.

A standalone storm paragraph materializes one stack trigger through `StormHelper`, whether the card is built
from a definition or from the legacy keyword binder (CR 702.40). The trigger looks up the cast's position in
the shared turn ledger once. `SpellCopier` uses the retained cast choices and offers a fresh target choice for
each copy, including when the original left the stack (CR 608.2h, 707.10c). A permanent spell copy uses the
same token resolution as other spell copies (CR 608.3f). A spell's own cast trigger (storm, cascade) belongs to
the player who cast it, also when another player owns the card (CR 112.2, 603.3a).

A standalone demonstrate paragraph builds a stack trigger that keeps the exact spell that was cast
(CR 702.144a, 608.2h). Accepting makes one copy for the trigger's controller. After that copy is placed,
the controller chooses a live opponent, who may retarget a second copy of the original (CR 115.10, 707.10c).
The second copy resolves first. Each copy has its own controller and emits a SpellCopiedEvent (CR 707.10).

An "as though it had flash" permission is checked for the actual caster and the proposed spell's characteristics (CR 109.5, 601.2a, 601.3, 609.4, 702.8a). `TimingRules` consults the game's flash grant registry. A typed battlefield permission follows its source's effective ability and current controller (CR 611.3a, 613.1f). A cast still requires its own zone permission, payment and priority.

Printed and granted cascade use one cast trigger per instance (CR 702.85a, 702.85c). The firing records the spell's announced mana value, including X (CR 202.3e, 601.2i). It keeps that value if the spell leaves the stack (CR 113.7a, 608.2h). Cascade checks the resulting spell as well as the exiled card, uses the resolving cast pipeline, and returns the remaining cards in private random order.

`StaticSpellKeywordGrantDef` registers its battlefield provider when its face is active (CR 604.1, 611.3a). When the spell becomes cast, only registered sources that still have the ability and are controlled by the caster can give it cascade (CR 109.5, 613.1f). A grant can name spell characteristics, a zone, a mana-value range, or an ordinal. The turn ledger records earlier casts from exile and casts paid with Treasure mana, including casts made before the source arrived and spells later countered. A spell copy put on the stack is never a cast for these abilities (CR 707.10).

### Changing targets

A generated counter instruction that can name an ability uses a typed stack selector. It offers the permitted kinds from
the live stack and holds each activation or firing by its entry ID (CR 115.1a, 601.2c). Mana abilities resolve without
using the stack (CR 605.3b, 605.4a). A copy has its own entry. A source leaving or changing control does not change an
ability already on the stack (CR 113.7a, 707.10). Resolution rechecks the selected entry before countering it (CR 608.2b).
Countering an ability removes that entry and leaves its source where it is (CR 701.6a). A live effect that protects
a spell or ability from counters is checked when the counter resolves. The protected entry is still a legal target
(CR 101.2, 608.2b).

A cast or activation matches targeting triggers at target choice, before payment (CR 601.2c, 602.2b, 603.2e). The proposal retains each match with the source, controller and values it read at that point. Once the action commits, the targeting event names the exact stack entry and releases those firings to the ordinary APNAP order (CR 603.3a–b). A reversed proposal discards its provisional matches and uses no trigger allowance (CR 734.1). Rules copies, triggered abilities and target changes to existing entries match and publish together.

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

**State triggers (CR 603.8, 122.1).** "When there are N or more [word] counters on [source]" and "When [source] has N or more [word] counters on it" are `TriggerDef.SelfCounterState`. The trigger manager samples registered state triggers on each settled board change, including a change during resolution, and checks them again before priority. Simultaneous writes share a sample. Counters paid as a cost put the trigger above the activation. It does not trigger again while a firing for the same object waits or is on the stack; a countered firing triggers again if the counters are still there, and a source that left and returned is a new object (CR 400.7). "Exile it. If you do, ..." is `EffectDef.IfYouDo`: the second instruction is done only if the source left the battlefield by the first (CR 608.2c). It is a row of its own events (`SelfCounterStateRow`), which claims the life gain. It is no event row of the product: an instruction that leaves the counters as they were would trigger it again without end, so each other instruction needs its own games.

A control-state trigger uses the same mechanism for conditions such as having no Islands. After it fires, a later change to that condition does not cancel it. An instruction to sacrifice the source still requires the same permanent under the resolving controller's control (CR 400.7, 701.21a).

### Draw replacements

A draw instruction settles count replacements before processing its individual draws. The drawing player orders
the applicable single-draw replacements and answers any optional offer before the library card is seen.
The selected replacement finishes before the next draw (CR 121.2, 121.6, 614.5–6, 616.1).

### Draw triggers

"Whenever you, an opponent or a player draws a card", and the second to fifth card each turn, are `TriggerDef.PlayerDraws` and one event row of the trigger product. There is one `CardDrawnEvent` for each card (CR 121.2). Its `Ordinal` is the card's number in the drawer's turn: match that, not the player's live count, which has moved on when a match is held back.

### Copying a spell

An effect that copies a spell calls `SpellCopier.PushCopyAsync`. The default policy lets the copy's controller choose new targets from the live pool. An effect that just copies a spell specifies `SpellCopyTargetPolicy.Keep` and retains the original target slots and object incarnations without prompting (CR 400.7, 707.10, 707.10c). Both policies build a distinct spell through the same copier and put it on the stack through `OntoTheStack.PutSpellCopy`. A retained target must still be legal at resolution (CR 608.2b). Each copy put on the stack is announced once as a `SpellCopiedEvent`, never as a `SpellCastEvent`, so it is not one of the turn's spells (CR 707.10); a copy that is cast is a cast alone (CR 707.12). "Whenever you cast or copy" is its own trigger record, `TriggerDef.SpellCastOrCopied`, on the `your-cast-or-copy` row of the trigger product: it watches the two events' base, `SpellCastOrCopiedEvent`, and no reader proved by casts alone takes it.

`SpellCastOfChosenCreatureType` links to the creature type chosen as its source entered. It checks the source's controller and the announced spell's current subtype at the cast event (CR 601.2i, 603.2, 607.2d, 614.12). A kindred spell can qualify, and changeling contributes creature types on the stack (CR 308.2, 702.73a). With `CopyTriggeringSpell`, a match retains that exact stack occurrence for the firing, including its last-known face if the card leaves and is cast again. The same typed firing and spell programs restore that occurrence in a fork. The copy keeps the cast's targets and belongs to the firing's controller (CR 603.3a, 608.2h, 707.10).

An enchantment entering as a copy makes its own creature-type choice for its copied trigger. A permanent that becomes a copy while already on the battlefield skips the entry choice. To qualify a later cast, the trigger requires a choice recorded for its installed copy effect (CR 607.5, 614.12, 707.2).

## Answering a "you may" for every time (CR 603.5)

A triggered ability's own "you may" (`TriggeredAbility.OptionalPrompt`) carries `YesNoViewDto.AbilityKey` when a
client may remember the answer. The engine still asks every time; a bot and a replay see no difference. The key is
the source's name, the declared question and the order among that card's abilities asking in the same words, so
cards of one name share it and two abilities of one card do not. It is given only when the source prints the
ability (a gained or copied ability and a token's have none: the name does not identify them, CR 613.1f, 707.2,
111.4), the ability's controller still controls a source on the battlefield, the firing has no targets, modes or
damage division, what is offered is what was declared (not changed for the firing), and the instruction is on the
allow list in `Abilities/RememberableInstruction` with nothing after it on the printed line. Payments, searches,
sacrifices, discards, "it" and "that creature" wording, reflexive triggers and questions asked inside an effect's
body carry none. A hand-written card gets a key by wording its `OptionalTriggerPrompt` as its printed line
("Name: put a quest counter on this enchantment?").

A triggered instruction can refer to a scalar supplied by its event. The triggered ability grammar checks that
the event supplies the right kind of amount. For an individual combat hit, it is the damage actually dealt after
prevention (CR 120.4b, 510.2). The amount and the controller belong to the firing and follow it through copies and
replay (CR 603.3a, 707.10). An optional draw asks once for the whole instruction, and each draw is still processed
separately (CR 603.5, 121.2, 121.6b).

## Activating an ability (CR 602.2, 606; #4605)

`ActivationPermission` checks that the source still has the activated or loyalty ability, that the ability works from its current zone, and that the player may activate it (CR 113.6, 602.2, 606.3). The controller activates abilities of permanents and objects on the stack, with the owner as the fallback when there is no controller. In other zones the owner activates. The priority offer and dispatch use the same permission check. The activation establishes permission during the announcement, before costs are determined and paid (CR 601.2e, 601.6, 602.2b). If control changes or the source leaves while the player pays, the locked costs still need to be payable.

`ZoneAbilityFamily` defines the hand line that pays fixed mana, including hybrid, and discards its source to create a Treasure. The old text binder and generated definitions use that frame with `ActivatedFrom = Hand`. `CostDef.DiscardSelf` binds to the actual card and pays through the discard path, so replacements and triggers see the cost (CR 601.2h, 602.2b, 701.9a). The resulting ability goes on the stack and resolves for its controller independently of the card (CR 113.7a, 605.1a). A fork carries the paid activation with its source and controller remapped. Copies of the activation retain its effect and pay no cost (CR 707.10).

A mana ability asks the same rule (CR 605.3a, 113.6, 602.2): `ActivationPermission.WhyNot(IManaAbility, Player)` through `ManaAbilityActivator.Allows`, which adds the ability's own gates (`CanActivate`). The source has the ability when it is attached to the card and not lost; for an intrinsic ability marked with `ManaAbility.GivenBy`, `EffectiveManaAbilities.Gives` checks the current land type and ability loss whether a printed frame attached it or a layer effect supplied it (CR 305.6, 613.1d, 613.1f). It works from the battlefield unless it declares another zone (`ManaAbility.ActivatedFrom`: Simian Spirit Guide's hand). A `ManaPaymentPermission` belongs to one player and is in no zone, so only that player uses it. `TurnDriver.DispatchManaAbility` judges before it asks the player anything (the cost choice of a sacrifice cost, CR 701.21a) and returns false when it refuses, which `PriorityLoop` treats as any refused action: a bot passes, a person is asked again. Priority, payment and the battlefield snapshot read the ordered effective abilities through `Payment.AbilitiesOf` (CR 305.6–7, 613.1d/f). Priority asks `OfferDryRun` which can be activated immediately. Payment checks the same permission and can sequence a feeder before a mana filter (CR 601.2g–h). The pass-only shortcut uses the immediate query, and bot search omits standalone mana actions. When the submitted colour names several usable abilities, the facade asks the player to choose one before costs are paid. The choice names an ability on the offered incarnation of its source (CR 400.7). The dispatcher rechecks permission and payability before paying. Unspent mana empties as each step or phase ends (CR 106.4, 500.5).

A line whose set is read from the game (`OutputSetMana`: "could produce" and commander identity) also has one ability for an empty set, usable only then: the permanent taps, adds no mana and is not "tapped for mana" (CR 605.2, 106.5, 106.12a). It is offered and activated like any other (`ActivateManaAbilityCommand.Color` "" when it is the only usable one, else "0"), and `ManaAbility.TapsForNothing` keeps it out of every payment, `ManaAvailability` and the bot's mana pick.

At priority, a departure during an object cost withdraws the choice. The dispatcher checks the source and payer again before offering the cost from the current position. During mana production, `ManaAbilityActivator` settles returns and takes up pending departures at `DepartureBoundary.Mana` before depositing anything (CR 104.3a, 605.3b, 800.4a). Once the cost is paid, loss of the source alone does not stop production for a surviving player (CR 113.7a). An unpaid activation or a departed payer can leave the proposal short of mana, so the existing journal handles reversal (CR 734.1). Errors in replacements and replay propagate to the driver.

The priority offer and the activation pipeline pass the activating player to
the same condition check (CR 602.5b, 109.5). On the battlefield this player
is the source's current controller. In a graveyard the card has no
controller and its owner is the player who can activate it (CR 108.4, 602.2).

`Majik.Core/Game/Activating/ActivationPipeline.cs` is the one way an activated or loyalty ability is activated: stage 602.2a, then 601.2b to 601.2i (CR 602.2b), on the same pipeline, journal and payment stages as casting (`Majik.Core/Game/Proposals/`). `ActivationTotal` is the one pricing of an activation (#5148): a mana cost that depends on the target (`ManaCostCost.ReadsTargets`, an equip cost) is given the targets and never reads the ones an ability object holds; the offer asks whether some legal target makes it payable, and the target prompt lists those targets. The total is locked in at 601.2f, the cost choices and the payment are asked in 601.2g, and costs are paid only in 601.2h; a loyalty cost is one of them. A refusal reverses the journal and publishes `ActivationReversedEvent`, and `PriorityLoop` treats it as it treats a refused cast. An accepted action is dispatched in one place, `PriorityLoop` with the dispatchers `TurnDriver` gives it; the facade has none of its own. A mana ability is not proposed and does not use the stack (CR 605.3). `ActivationPipelineGuardTests` fails on a second path, and the build fails on a `Stack.Push` outside `OntoTheStack.Put`, which the two commit stages, the trigger drain and `SpellCopier` call (#4608, #5300).

The fixed-mana pump that grants trample to another target creature uses `TargetRules.NotItsSource` when choosing its creature (CR 115.1c, 602.2b). Any controller’s creature is eligible if it satisfies the ordinary targeting rules. The selected incarnation must still be legal at resolution (CR 400.7, 608.2b). Both continuous changes apply to that creature and end at cleanup (CR 611.2c, 613.1f, 613.4c, 514.2).

A self-cycle trigger matches the card named by the cycling cost's event (CR 702.29c, 702.29e).
The trigger manager checks that card in its destination zone and carries its new object identity and the payer into the firing.
The activation and trigger occupy separate stack entries, and the trigger goes on top when pending abilities are announced (CR 603.3).
A copy of the activation pays no discard cost (CR 707.10). A destruction sweep selects the union of the named types and moves
its victims in one batch (CR 701.8, 603.10a).

**"Abilities of <kind>" means abilities of permanents** (CR 109.2). Mana spent only on "abilities of artifacts" pays no cycling or other ability of a card in a hand or a graveyard; "abilities of artifact sources" pays it. `ManaSpendContext.ForAbilityCost` records `AbilitySourceIsPermanent` when it is built, so an ability whose cost sacrifices its source is still an ability of a permanent while its mana is paid (CR 601.2h, 602.2b). A hand-written `SpendRestriction` of the first wording reads it (Eldrazi Temple).

A text-built mana ability whose line has a cost beyond mana and {T} is read whole by `CostedManaLine` (`Majik.Core/CardData/`) and lowered to ordinary `ManaAbility` objects, one per choice; `OracleManaBinder` removes the line before its other patterns run. It reads "{T}, Pay {E}…: Add …" (CR 107.14) and "{T}, Pay N life: Add …" (CR 119.4, 119.8) with a plain list of outputs; a "Spend this mana only …" sentence is taken off first and restricts the mana (CR 106.6). Any other wording stays unbound and in the mana inventory (`Majik.Core/CardData/unresolved-mana-lines.tsv`), never bound in part (a printed condition or rider keeps its own binding, as Spire of Industry's and Boseiju's do). The ability pays the energy itself (`ManaAbilityCosts.PayEnergy`), life is paid by the one payment rule (`ManaAbilityCosts.PayLife`, `LifePayment.CanPay`), and nothing captures the source or a player, so a control change or a copy pays from its own controller (CR 602.2b, 707.2). A factory that owns such a line lowers it the same way (#4074).

Ferocious tap mana checks whether the activating player controls a creature with effective power at least four before paying the tap cost (CR 207.2c, 602.5b, 605.3a). `FerociousManaFamily` reads the complete paragraph into a `TapManaDef` with an activation condition. The definition and text binder use the same condition for the chosen bearer and controller. Ordered payments evaluate it with the taps, counter changes and departures that have already occurred. If the available activations only tap sources and move mana, the search can decide independent starts first when no characteristic writer reads either change.

The payment search also checks which facts a departing object can change. Devotion reads its controller and the relevant symbols in its mana cost (CR 700.5). A continuous effect's direct writes apply to its possible recipients, including when another layer could change which objects match the selector (CR 611.3a, 613.6). A static ability that the effect grants can still write on other objects. When a dependency remains possible, the search keeps the affected activations in order.

`LandCountManaFamily` binds a fixed tap-mana line that requires a minimum number of lands (CR 109.5, 602.5b,
605.3a). `TapManaDef` carries the exact count into `ManaRead.Controls`, which counts the controller's current land
objects through the type layer. The source counts while it is a land, and tapped lands count until they leave.

`EffectDef.LookAndTakeToHand` looks at the top cards of the controller's library, lets them reveal one card that a `CostSpellFilter` describes and take it to hand, and bottoms the rest in a random order (CR 401.4, 608.2c, 701.20). It is not a draw, a shorter library gives what it has, and only a card that is still the object looked at moves (CR 121.1, 400.7). `CardText/LookAndTakePhrase` reads the effect apart from any frame. `LookAndTakeActivationFamily` plugs it into an activated line whose costs are mana without X, {T} and sacrificing the source; the text binder binds the same frame, so a card with a second unread line still has this ability. The triggered product also reads the phrase as one untargeted instruction. The ability's controller looks, and the choice to take a card is part of that instruction (CR 603.3a, 608.2d). Spell lines and the wording "in any order" are separate shapes.

`EffectDef.ReorderLibraryTop` looks privately at a fixed prefix of the controller's library, orders that prefix, and can offer a shuffle (CR 401.4, 701.20e, 701.24). A card that left and returned, a changed prefix, or an intervening shuffle invalidates the pending order (CR 400.7). The order changes no zones and produces no keyword action. A later draw paragraph composes as its own instruction and runs after the shuffle choice (CR 608.2c). The choice carries only the known top card to the seat, so the bot can weigh keeping it against shuffling without inspecting the rest of the library.

`EffectDef.ShuffleRedraw` snapshots the named players' hand or graveyard cards and sends them through one awaited zone-move batch. Commander and other move replacements apply before the batch commits. Each affected library then shuffles, even for an empty set. Finally the active player makes all of their draws, followed by the remaining affected players in turn order (CR 101.4, 121.2c, 701.24d, 903.9b).


Declare a mana ability's mana price with `ManaAbilityCosts.PayMana` or as the mana part of a combined cost. `ManaAbility` checks and pays that price from the current controller's pool, accounting for spending restrictions (CR 109.5, 106.4, 106.6, 602.2, 605.3). The payment search checks the same declaration against the projected pool. The source can change controllers while mana stays in the pool of the player who received it. A callback receives the activating player, including when paying the cost moves the source to another zone. Declare an object cost with `ManaAbilityCosts.Pays`. `ManaAbility.CanActivate` checks that same component for the current controller, including when the source changes control (CR 602.2, 605.3a, 601.2h).

A tap mana ability with `TapManaDef.DoubleOutputIf` keeps one choice per printed color. A fixed output with `TapManaDef.Alternate` substitutes its second bundle when its condition holds. Both read the activating player's effective battlefield after paying the tap (CR 605.3b, 608.2h). The payment search projects the same read after each candidate activation. It follows layer dependencies to group independent taps and preserves the order of costs that can change the answer. If the amount is unknown, a plan can spend units guaranteed by both resolutions with compatible replacement and trigger choices. Live activation deposits the full output. Any surplus stays with its originating source in the activating player's pool (CR 106.3, 106.6).

A counted tap frame reads the amount for the activating controller after the tap (CR 109.5, 605.3b, 608.2h). One chosen color supplies the full amount, or the frame supplies one printed type. The count of opponents declared attacked this turn stays fixed throughout payment, including when a previously attacked opponent has left (CR 508.6, 800.4i). A greatest-mana-value read of commanders you control uses the current battlefield, including borrowed commanders, with the designation of each card and the mana value of its current face or copy (CR 202.3, 903.3). It can change as earlier costs remove a commander or end a control effect. The payment search groups such sources by the counted amount only when the opening board and available costs prove that the amount stays fixed. Otherwise each activation reads the projected board after its costs. While mana values stay fixed and the counted commander is already the greatest on the battlefield, the amount can only fall, so the opening amount still bounds what is left to make. If it could rise there is no bound. A player can tap for zero (CR 605.2), and no payment is offered such a tap unless an earlier activation could raise the amount. Restrictions and duration go on each unit through the ordinary mana deposit and replacement path (CR 106.4, 106.6, 500.5, 614.1a).

A fixed restriction to casting a creature spell of a named creature type uses the same `CostSpellFilter` in `TapManaDef.SpendOnly.Spells` and the Oracle mana binder. `SpendOnlyDef.AbilitiesOf` adds "or activate abilities of" such permanents (CR 109.2), as in "cast Dragon spells or activate abilities of Dragons"; restrictions built from equal data are equal, so the mana of two such sources groups in the payment search. The abilities' source is read as it is when the mana is spent, or as it last existed if it left after the activation began (CR 608.2h). Both card type and subtype are checked on the proposed spell. Each mana unit keeps the restriction through replacement, departure of its source and game copies (CR 106.4, 106.6, 601.2a, 702.73a).

For "of the chosen type", mana production binds the type chosen for the object that made the mana, using its last known information if a cost moved it (CR 106.6, 400.7, 608.2h). The payment offer and live production both use the bound restriction, including on each unit added by a replacement (CR 106.6a). An eligible spell or ability source is checked when the mana is spent.

CR 106.12 and 605.1b distinguish a permanent tapped for mana using its own tap symbol from mana entering a pool. The trigger manager snapshots the triggered mana abilities that match the event. The mana engine resolves their choices and effects during the activation or deposit (CR 605.4a). A tap trigger reads the originating ability's production after replacements. Each added unit retains the trigger's source, duration and spending restriction. The payment search projects the same alternatives and validates the units it spends. A reversed activation takes back its bonus units, reversible damage and pending triggers together (CR 734.1).

A resolving mana instruction evaluates its quantity once. Mana Geyser counts tapped permanents with the effective land type that the spell controller's opponents control. `EffectDef.AddMana` deposits the amount through the resolving mana path. An ordinary cast records its card on the stack. A cardless spell copy records its own spell ID, and its controller and copied snow characteristic govern production. The pool, spending receipt and payment replay retain that identity (CR 106.3, 106.4, 107.4h, 112.1a, 608.2h, 707.10).

Tapped-for-mana abilities fire once on the originating tap. Mana-added abilities match the final addition against the source’s land type, the recipient and the chosen color. The replacement bus supplies the possible orders (CR 616.1). An addition that repeats on its causal path draws the game only if its mandatory firings have no finite completion (CR 104.4b, 733.4). To price a cost, the planner combines terminating outcomes of every sibling firing until it finds no new bounded mana totals. The payment witness keeps the actual units and choices, including replacement orders. A player may repeat an escapable addition and choose a different order to stop. An active unspent-mana reader keeps a repeated player choice open. A deterministic recurrence with a live reader observes real deposits against a bound taken from starting pool, board and effect values, including power and toughness. A non-pool board change restarts the count. The bound includes 1,000 extra cycles for constants in opaque effects. With a reader active the planner may omit a chain. A player can activate it manually and pay from the resulting pool. An unplanned bot takes a shortest known exit or concedes its seat once its choice repeats without a known exit.

Payment commands echo the option number from the prompt. A distinct number identifies each selectable triggered-mana output so the plan and replay keep the player's choice even when the payment spends only base mana. Priority and bot X estimates count the largest total of each independent firing. Independent copies with the same bonus choices share one payment option per color distribution. Each option retains its concrete source units and trigger choices. Offers, auto-pay and the manual source list use the same payment search. A filter activation spends specific floating units before producing its output. Another filter may spend those units. Plans that omit the activation inputs are reconstructed against their ordered activations and final unit assignments. When no activation costs mana, the search can match the remaining typed and generic pips directly. The budget limits the number of visited states retained for reuse. A full cache still searches the remaining choices.

Bot payment records keep the units spent on each mana activation as well as the final assignment (CR 106.4, 605.3a). Each input names its position in the pool immediately before that activation, where a unit may already have been floating or just produced by an earlier activation. Replay rebinds those positions to the current projected pool and uses the normal payment checks. Earlier records without activation inputs still infer those choices from their final assignments.

With fixed production, the ordered search bounds what filters can add after their activation prices (CR 601.2g, 605.3a). A repeatable conversion that spends at least as much as it makes cannot increase the size of the pool. The search can count the mana types a cost needs together, so a price such as {B/R} spends one of those units however it is paid. It also bounds what remains for a color needed more than once. Tapping a permanent for another ability's cost uses the same tap that could have made mana. Once there is a payment, gains beyond what the remaining free taps can supply also bound the number of steps that must cost more than a tap.

A static grant of a fixed tap-mana ability belongs to each creature in its current group. Rishkar reads creatures its controller controls with any counter (CR 109.5, 122.1, 611.3a, 613.1f). The compact payment search checks the exact grant and tap eligibility after each earlier activation and searches in order if its proposed sequence fails (CR 302.6, 605.3a). `PaymentCharacteristicStability` follows the grant's characteristic dependencies through the layers. When tapping and moving mana preserve the grant and its tap eligibility, the ordered search can decide those taps together with ordinary sources and use their mana to fund priced activations. Counter changes and departures stay in activation order. A summoning-sick creature must have known haste to pay a tap cost. Mana already added to the pool remains when a later activation removes the grant (CR 106.4).

An unrestricted fixed-mana self pump uses the same activation pipeline each time its controller has priority
(CR 602.2). The resolving instruction applies to the exact battlefield object referenced by the activation
(CR 400.7, 611.2c). Its fixed power and toughness modifiers apply in layer 7c and end at cleanup (CR 613.4c, 514.2).

An intrinsic printed color protection line builds one typed protection ability per color, in printed order (CR 702.16g). A leading flying or first strike keeps its own combat marker. Targeting, attachment legality, blocking and damage prevention use the same current protection and source-quality checks (CR 702.16b–f).

### Shared activations and skipped turns

If a printed ability says any player may activate it, each seat sees the same permanent's ability in its own priority offers when legal. The activating player controls the ability on the stack, pays the costs, and chooses the targets. The permanent remains the source (CR 109.5, 113.7a, 113.8, 602.1b, 602.2). Sorcery timing, their turn and their draw step refer to the activating player. An ability limited to any upkeep may be activated during another player's upkeep (CR 117.1a, 602.5d).

Resolving a skip schedules the printed number of that player's upcoming turns to be skipped. Extra turns can be skipped as well. The turn driver takes a skip before starting the turn, so no step begins for it (CR 500.7, 500.11, 614.10a).

### Damage sweeps by flying status

`ActivatedRevealDamageFamily` reads the tap activation that reveals every live player's top card, then has each player draw. The greatest mana value is taken from the saved reveal. If it is positive, the resolving effect picks one remaining opponent from the game's public random stream. The damage uses the source's current or last known characteristics and goes through ordinary prevention (CR 101.4, 113.7a, 115.10a, 120.4, 120.8, 608.2h, 701.20, 800.4a).

`ActivatedFlyingSweepFamily` reads fixed mana activations that have their creature deal a printed amount to each creature with or without flying. The typed effect checks effective creature type and flying at resolution. A printed “other” excludes the activating source's incarnation. The qualifying creatures receive damage in one batch under CR 120.4 and 608.2c.

### Boast and speed

Boast (CR 702.142) uses the activated ability's keyword identity. The source object's attack history and its own uses of that ability are checked by the normal activation stages. An effect like Birgi's alters the number of uses. The activation announcement identifies a boast for triggered abilities that ask.

Start your engines! starts a player at speed 1 during state-based actions (CR 704.5aa). The player keeps their own speed and advances through a triggered ability when an opponent loses life on their turn (CR 702.179). Max speed is a copiable static ability that grants its child in layer 6 while the current controller has speed 4 (CR 613.1f, 702.178 and 707.2). The same self-grant supplies ability and keyword queries. It functions on the battlefield by default and in the zone the granted ability specifies, such as the graveyard for a Surveyor. A card outside the battlefield or stack reads its owner's speed (CR 109.5).

Max speed and a station symbol are one mechanism: `AbilityCondition` (CR 611.3a) says what must hold, and each ability under it is a `ConditionalSelfGrant`. `StationSymbolDef` ("N+ | …", CR 722.2) grants its abilities while the permanent has N or more charge counters; with a power and toughness box it is also one effect from layer 4 that adds the Creature type and sets base power and toughness in 7b (CR 722.2b, 613.6). Abilities under that box start in layer 4 with it, so losing all abilities takes them only when it is later (CR 613.7). A station card has no power or toughness in any other zone (CR 722.2c): `PrintedFace` reads none for it.

Bots station through one judge, `StationPolicy`, asked by the heuristic bot, the client's bot and the search's action list: only while a symbol is above the counters; before combat only with a creature that cannot attack, unless the permanent becomes a creature that attacks now with at least that power; never a blocker needed to stay alive through every opponent's turn; the weakest creature that reaches the next symbol, otherwise the strongest. `StationRepeat` lets both bots station again in the same turn while the last one was paid. A tap cost whose creature's power counts says so in `TapRequirement.PowerCountsFor`.

## Paying mana (CR 601.2g–h, 605.3a)

For sunburst, converge and conditions such as adamant, the engine's proposal pays attention to the mana the spell will count. It uses the locked cost and the ordinary proposal's mana ability cost tier, tapping the fewest sources that can provide the preferred payment. The payment view carries the measure, any printed threshold, and the proposal's result. Both bots use the same proposal and cap draws by the life and library cards they can spare.

`ManaPaymentResolver` uses the same ordered activation plan for an offer, a payment proposal, a named-source answer and the bot. An occurrence records the chosen ability, mana spent on it, any objects it takes, and the mana it produces. `ManaPaymentState` projects those costs against the resources still available and reserves what the spell itself needs. A tap cost and a sacrifice can use one creature in that order. A second tap or a second sacrifice cannot reuse it. The compact suffix search applies to independent one-use sources. Repeatable and competing sources use the remaining resources and spend restrictions to prune the search.

Which sources auto-pay taps among equals (`Costs/ManaPaymentKeptCreatures.cs`; the order is `CreatureRank`, stated next to `CostRank`): other permanents before creatures, then creatures that can neither attack nor block, then those that could only block, then those that could still attack. The search and its ranking are not changed: when a selection that will be paid or shown taps a creature, the selection is made again with the lowest rank first, then without every creature above each rank (at most one search a rank, so a source that makes more mana can still stand in for two lands where some creature is needed anyway), and taken only if it taps less useful creatures and gives up nothing: no dearer cost and no further sacrifice (#4075), as much mana that affects the spell (#4384), no more damage from mana triggers, and what stays untapped pays a later cost as well (`LeavesAsMuch`): no less mana in all, and for every set of colors as many sources and as much mana (a Forest and a Mountain pay {R}{G}, a Taiga and a Wastes do not). Restricted mana counts for its own restriction (CR 106.6), and {C} and {S} count while a card in the payer's hand or command zone has one. It may tap two lands instead of one creature that makes two mana, never a Sol Ring for {1} instead of Llanowar Elves. Within a rank it tries first the sources that make no color the tapped creatures lack, then those that make less, so a Forest that gives up nothing is found behind a Taiga. The auto-pay cost notes (`AutoPayCosts`) read the same payment. A selection that took more than 512 states to find is left as it is. Yes/no affordability questions skip it, and sources a player names are not changed.

Which search answers (`Costs/ManaPaymentCostedSources.cs`, #5798). The compact search handles free sources and the order-free ones: a `{T}` ability used once that costs only life, damage to its controller or energy (`ManaPaymentState.IsOrderFree`). Their order changes no verdict, so it takes each only within the life and energy the payer can spend, prefers the fewest sources, then the least life and damage, then the least energy, and lists the life paid before the damage dealt (CR 119.4, 120.3). The ordered search handles every other reason (`OrderedReason`: a mana price, a cost component such as tapping another permanent, counters, sacrifice or discard choices, opaque, repeatable or state-reading abilities; a repeated source, tap choices). It decides the plain and order-free sources first (`Costs/ManaPaymentPlainPhase.cs`, #5808, #5862): a `{T}` ability whose only cost beyond the tap is life, damage or energy, with a fixed output of unrestricted mana and no other role in the payment, and a tap-only ability with an opaque condition or output, which is activated before anything is paid (`ManaPaymentState.ReadsTheBoardFirst`, #5903). A mana ability that costs more than its tap declares what it reads (`ManaRead`; guard `ManaAbilityCostsGuardTests`). Mana abilities may be activated in any order before costs are paid (CR 601.2g). When these taps cannot change a later characteristic read, they go to the front of the plan: opaque reads first, then life payments, then damage (CR 119.4, 120.3). That pass keeps one state per distinct result (the coloured symbols still unpaid, the spare mana a price can name, a count of other spare mana) and per price worth telling apart (sources, life paid, life and damage, energy), and the ordered search runs once from each result no other result beats. A life payment with no mana price, no other cost and a fixed output (`PaysLifeAhead`: Spire of Industry, Channel) has nothing that must come before it, so the ordered search does not count the decided sources' damage against it and the plan makes it before them (#5903). A repeatable one is not activated once the pool holds as much of its mana as any payment could use. A source that costs life, damage or energy stays in the ordered search where the order can matter (`DecidedFirst`): beside an opaque ability that costs more than its tap; and, for damage, beside an ability that pays life and has a mana price when the life total does not cover every source and none is kept back (#5923). Among payments it finds, it takes the fewest sources, then the least life and damage, then the least energy, then the fewest sources that spend more than a tap (a mana price, a counter, a sacrifice). States no longer grow with the subsets of the plain or order-free sources; they still grow with the other sources, except that a life or energy budget that cannot fund a cost refuses it first. A question whose only priced sources are order-free never enters the ordered search and visits at most sources x (the cost's remainders) x (life + 1) x (energy + 1) states per search; auto-pay then asks with every priced source first and halves to the fewest, one search when nothing pays and about log2 of the priced sources when something does. With a filter or a source searched in order it adds priced sources cheapest first, as before. Sources searched in order that nothing tells apart are searched as a group (#6467, `Costs/ManaPaymentSourceGroups.cs`): same name and number of required uses, the same abilities (price, life, damage, energy and each unit they make once mana triggers and replacements are applied), the same restricted mana able to pay an ability of theirs (CR 106.6), and none that another cost chooses, taps, takes or names; only abilities that tap their source, cost what the payer has and make a fixed, declared output. One untapped member is tried per state, so a state holds how many of a group are tapped, and the payment found is the one a search over each source finds. When a source has a mana price, the state also counts together unrestricted mana of a type that neither the cost nor a price names (CR 107.4b), mana that differs only in the source that made it is one way to pay a price (both except in a manual payment whose floating mana may cover the generic part), and a cost above what every source makes over its price is refused without a search. When the search ranks plans and the same source can tap for free or as part of a cost, it keeps the spare colours apart. This preserves the first visit to each distinct pool and the choice of activation. A yes/no question (an offer's affordability check, `ManaAvailability.CanPayWithAnySource`) stops at the first payment it finds and never ranks payments.

When auto-pay keeps the last life or the cost reserves life for later, the compact search counts fixed damage from independent mana triggers against that budget. Otherwise it puts independent life-paying taps first. When each of those taps causes the same amount of damage, the budget includes one extra hit because the final trigger resolves after its life payment. Every earlier hit must leave enough life for the next payment (CR 119.4, 605.4a). The ordered search handles unequal hits. Protection uses the damage source's effective qualities and respects effects that make damage unpreventable (CR 702.16e, 615.12).

The ordered search counts equivalent resources for costs that choose objects (CR 601.2g, 605.3a). Two resources share a class when their activation options and eligibility for every choice agree and the payment cannot tell their identities apart. A class has separate counts for untapped, tapped and spent members. This keeps a creature available to sacrifice after it taps. The plan records the concrete abilities and objects in the existing selection order. A repeatable outlet's opening candidates bound its total output when eligibility can only shrink. If earlier activations can change which objects qualify, the search and named plans read the projected battlefield before each choice, including permanents that return to the payer's control (CR 611.2b, 613, 701.21a).

Affordability distinguishes a legal payment, proof that no payment exists, and a stopped search. An order left out because the board can't be projected past it (a control effect that is not data, for example) also counts as stopped, never as proof. The ordered search keeps a witness it already found and shares its budget among Phyrexian splits. After a cutoff a remote player can still cast, activate, suspend or accept an optional payment during resolution. The existing mana prompt accepts an explicit ordered plan and checks it before making mana. A refused answer leaves the prompt open, and cancelling abandons the payment. An automated seat uses a permitted payment it can establish or skips the action. The ordered-search diagnostic records the cost, public board, stop reason and whether a witness survived.

A filter still needs an earlier source or floating mana to pay its price. Independent taps can supply that mana in the plain phase. When sources can each be used once and their output cannot grow, the gross output ignoring prices bounds what any ordering can pay, even if a replacement changes life during payment. Only a plan with actual funding units can authorize the activation (CR 601.2g, 605.3a).

**The prompt's list of payable sources** (`PaymentRequest.Options`, `ManaPaymentResolver.OptionsFor`; `Costs/ManaPaymentUsefulSources.cs`) names each source some accepted payment uses. Where a filter or an ordered source is on the board, a Phyrexian split the floating mana already pays needs no source (CR 107.4f). A source whose mana the cost lacks and that costs only its tap or its own sacrifice is listed once anything pays the split: added to a payment, it leaves the mana it replaces floating (CR 601.2g). On a fixed board (every ability shows all it makes, no condition another activation can turn on, costs only tap, own sacrifice, mana, life, damage or energy, each source used once) a proof rules a source out without a search: it follows the source's mana through the filters and lets the other filters take all the floating mana they could; equal sources share one answer (`Signature`); only the rest are searched, up to 2,000 states each, and only through the outputs the same proof leaves (a Treasure with one- and two-mana abilities is not searched for colors nothing needs). An ability whose condition is false and stays false is no way to pay (CR 602.5b). A source left undecided there is not listed; naming it is still judged in full. `ProblemWith` uses the same proof to refuse named sources. Other boards are searched for each source. A program's empty answer asks only for the reason (`WhyNoAutoPay`), never for the list.

Battlefield counts lose mana as the payment removes permanents. The opening output can rule out missing colors on those boards when mana bonuses also only shrink and no mana replacement can turn smaller production into a different color. Damping Sphere can cap two black mana at one colorless, then leave one black mana alone after a Swamp departs. The ordered search handles that case.

Damage replacements can declare necessary restrictions on sources and recipients. For example, a creature recipient excludes damage to a player, and a controller recipient excludes another player when control stays fixed. A creature-source restriction requires proof that every possible source stays a noncreature. When a replacement might apply, the ordered search tracks life and prevention after each activation (CR 613, 614.1, 615).

The transition evaluates each activation condition and output against the state left by earlier activations. It counts surviving permanents and remaining counters, and carries turn limits through the payment. A condition or amount available only as a live callback can run before a resource payment changes the board, hand, life or counters. The pool inventory guard lists these callbacks. A proposed order that loses a prerequisite is refused before the first activation.

Legacy power callbacks can declare the characteristics, zones and resources they read (CR 604.3, 613.4). The stability proof uses those inputs to group independent taps. A change to a declared input still matters, including life paid and cards leaving a counted zone. A typed effect's selection can exclude a departure when the fields needed to exclude it stay fixed. For example, a Treasure with no relevant mana symbols cannot change devotion (CR 700.5). The search reserves the mana guaranteed by a post-cost output when the projection cannot settle its exact amount. Live resolution deposits the actual mana in its original color and with its original source (CR 106.3, 605.3a–b).

Once the characteristic read proves control and type stable through the proposed activation costs, ordered payment checks which mana-added listeners can see the payer receive mana (CR 605.4a). A tap listener with declared inputs can take part in that chain while leaving equivalent taps eligible for grouping. Its output can depend on what the tap produced. A listener attached to a land outside the possible activations cannot see a tap in that payment. A reachable opaque callback, departure, redirect, rider, replacement or change to the active registrations can require the search to retain ordering. Ordered groups compare the exact producer of each bonus unit. The activated permanent supplies the origin for its own units when the plan chooses that source.

The stability proof follows the characteristics each effect reads and writes (CR 613). An anthem's power and toughness do not change a grant that reads creature type, control and counters. A change to an activated-ability grant does not register a mana trigger. For a proposed departure, the proof checks whether the departing object can satisfy a selector or contribute to a count such as devotion. It retains order when a relevant change remains possible.

The mana prompt shares one 6,000-state search allowance across its proposal, affordability, source list and auto-pay explanation. Cost notes use the selected proposal. When a list search stops, the prompt keeps possible contributors and explains the uncertainty. An answer that names sources gets its own bounded search. Squad and X prompts show a mana maximum only when a search proves it. The announced amount still goes through the ordinary cost check (CR 601.2b, 601.2g–h, 702.157a).

A named source may appear more than once in a mana payment. An ability with a chosen sacrifice or discard asks separately for each occurrence before the first one is activated. Auto-pay still leaves those choices to the payer. A life-for-mana permission from a resolving spell lasts until cleanup, and each activation spends the life named on that permission.

A mana activation can enable a later one even when its own mana remains in the pool (CR 106.4, 601.2g–h, 605.3a). Tap choices and counter costs can change what a later activation reads. If a named activation contributes no mana to the payment, the planner checks whether the remaining choices can still pay with their recomputed outputs and conditions. A counter can be necessary when it increases a later output that was already legal.

At a multiplayer proposal or declaration, a departure retires the pending offer. The engine checks the unfinished choice against the current board and builds any replacement offer from the live mana sources and cost objects. The cost locked under CR 601.2f, 508.1h or 509.1d carries through that retry. Completed mana activations remain in the journal and their output is available to the rest of the payment. If the action cannot finish, the journal reverses the action under CR 734.1, including its exceptions for library operations. A surviving client receives the replacement through the existing payment prompt.

For a declared characteristic condition, ordered payment reads the same layer engine on the board left by its earlier activations (CR 605.3a, 611.3b, 613). The view starts with the battlefield and adds the information requested by typed layer reads. A public hand or library count supplies only the number of cards (CR 400.2). Departed objects stop granting static effects, and taps and counter changes enter the layer view. An object reserved for another cost stays in the view until it leaves. An opaque writer makes its possible writes uncertain on the objects it can affect. Selectors and quantities inherit uncertainty through the objects their own zone, control and attachment requirements can reach. A known creature that meets an existential condition supplies it even when another creature has an uncertain characteristic. A switch with fixed recipients exchanges each recipient’s power and toughness together with the certainty of both values (CR 613.4d).

A basic land ability checks its own subtype, the Land type and the payer's control (CR 305.6–7). When all early layer effects preserve those facts, it can use the live characteristics. Creature animations and subtype changes otherwise participate in the typed layer pass so other selectors can depend on them. An attachment names its actual recipient, and a resolving effect can retain its source and a different fixed recipient. The search can group ordinary taps beside an ordered counter cost when the counter changes occur outside the early effects’ inputs. A later subtype read still checks the remaining objects, so sacrificing its sole witness can change the legal order. A counter or tap that can enable a later source stays in the ordered search even when the mana it makes stays floating.

Both payment searches can use an opening condition or output once they prove its declared inputs stay fixed (CR 601.2g, 605.3a, 613). The proof follows effects through the layers and checks which departing objects can affect the read, including that a token cannot add a card to a graveyard count (CR 111.7). During plan validation, the same proof can establish that a characteristic the projected layer view could not compute still has its opening value. Class levels are fixed during mana payment because leveling up requires resolution (CR 717.2a). The condition of a granted tap mana ability is proved when its granter cannot leave and nothing in the payment changes what the grant's filter reads: a Treasure that leaves takes only its own ability away (CR 611.3a).

An ordered search can count interchangeable self-sacrificing sources together when its remaining reads, costs and mana deposits cannot distinguish their identities. The payment still records the exact source, output choice and units spent on each activation. Costs that change life, taps, counters or relevant objects keep the order their reads require. For repeatable sources that consume declared sacrifice candidates, the opening candidates bound the number of activations that can fund the rest of a payment.

When a remaining read can change as tokens leave, the search still counts self-sacrificing tokens that are equal in everything the payment reads (`Costs/ManaPaymentExchangeableTokens.cs`; CR 109.3, 601.2g, 605.3a, 613). Two are equal when their values before any effect, their current characteristics, their owner and controller, their tapped and summoning-sick status and their abilities match, nothing else has happened to either (`PermanentState.IsUnmarked`, `ObjectState.IsUnmarked`), and no spell, ability, trigger, replacement or effect refers to either object. A tap mana ability a static grant gave is compared by the permanent that grants it and the definition the bearers have (`TapGrant`), so tokens with equal grants are still counted. An attached Aura, a counter, damage, a choice, a copy effect or any other granted ability keeps a token on its own, and so does any effect on the board whose inputs only its own code knows. A token another cost could take is also kept on its own. Every activation still sacrifices one named token, and each later read is judged on the board without it. With such a group, mana of a color that neither the cost nor a price names counts as generic when nothing can read the pool (CR 106.4, 107.4b). `ExchangeableTokenStateTests` fails on a new member of either state until it is part of that check.

**A choice of which sources to use** (`ManaPaymentResolver.SelectSourcesAllowing`, a bot's) does not activate an output that another ability of the same source covers (`Costs/ManaPaymentCoveredOutputs.cs`; CR 601.2g, 106.4, 107.4b): the same tap or sacrifice and nothing else, and mana that pays all the other's pays, where a type neither the cost nor a price names counts as generic. A Treasure given two mana beside its printed one is so tried for two. The same sources pay either way, and the payment made from them chooses its own outputs, so the player's plan, the payable check and the prompt's list are not affected. It applies only where a condition and an amount are proved to stay, and not while anything can read the pool, an effect's reads are not described, or something watches or replaces mana being added.

**What a bot pays with** (`BotManaPolicy.WillActivate`; CR 601.2g). A bot activates no mana ability that sacrifices or discards, except a source made to be spent (a Treasure, an Eldrazi Spawn, Lotus Petal). A bot seat sets `Player.PaysManaAsABot`, so the offer it receives counts only what it will activate (`ManaAvailability`) and it proposes no cast or activation it would cancel at the mana prompt. A person's offer counts every ability.

**A payment that uses every source named** (`Payment.PlanFrom`, a manual plan) is not searched past the point where the pool and the unused sources' largest outputs cannot reach the cost, nor, once a payment is found, past the point where no other could use fewer abilities that are more than a tap (`Costs/ManaPaymentOutputBound.cs`; CR 601.2g, 106.4). It cuts only branches without a payment or a better one, so the refusals are those of the full search and the plan is as good as its plan (two equal ones, such as the same activations in another order, can change places). The reach and the count of costed abilities apply only where each source is used once, no cost can remove a permanent that could raise another's output, and no amount can grow during the payment.

### The mana spent to cast a spell (CR 601.2h; #5665)

`Mana/ManaSpent.cs` is the one record of the mana spent to cast a spell: the units the payment spent, each a `SpentMana` (type, source, snow, Treasure), built once from the payment's receipt in `PayCosts` (`CastProposal.Spent`) and stamped by `BecomeCast` (601.2i) on the `Spell` and on the card's `CastStamps`, so the permanent the spell becomes keeps it and a new object (CR 400.7) does not. Every other read derives from it: `TotalManaSpentThisCast` is its `Total` (no setter), `WasFreeCast` is it being empty, and colours, snow, Treasure and source are `OfColor`, `DistinctColors`, `Snow`, `Treasure` and `From`. Life paid for Phyrexian mana, tapped creatures (convoke) and exiled cards (delve) are no mana and are not in it. A cast that spends no mana and a copy of a spell (CR 707.10) have `ManaSpent.None`. Mana paid for a tax or an additional cost is part of the receipt even when the base cost is waived (CR 118.9d, 601.2f–h). It holds values only, so a copy of a game shares it (`SimRebinder`). A payoff that asks about the mana spent ("{N} or more mana was spent", "if {R}{R} was spent", expend, converge) reads this record, and keeps no count of its own; `ManaSpentGuardTests` fails on a second place that makes or stamps one.

The Expend line for fixed damage to each opponent reads the casting tally and uses the existing damage funnel. It deals damage from the triggering ability's source to all of the firing controller's remaining opponents in one event (CR 700.14, 120.4, 608.2h).

A spell instruction reads its payment through `QuantityDef.CastManaSpent`. Its measures count distinct colors, total units or units of a specified type. The color count excludes colorless mana (CR 106.1). The instruction reads the resolving stack copy's own receipt or the exact source object's cast record, so the color count stays fixed across replacement choices and when a mana source leaves. The draw row uses that count for both draws and life loss, or follows the draws with the printed discard.

**Mana from a Treasure** is a fact on the unit (`ManaUnit.Treasure`), set as the mana is produced from what its source is then (CR 106.3, 613.1d): the live layer-4 subtype while the source is that object on the battlefield, else its last known information (a Treasure sacrificed for its own mana, CR 608.2h). Name, token status and ability text say nothing. `ManaUnit.IsTreasureSource` is the one read. Every production path records it (activated and triggered mana abilities, effects that add mana), a payment's projected units carry it too (they are matched by equality), and a payment that ends or starts such a type effect, by an earlier activation or by the source's own cost, re-reads it once that cost is paid (`ManaPaymentState.MarkedAs`). It does so only while an effect that can add or remove the Treasure subtype is in force (`TreasuresCanChange`), so Urborg, Blood Moon or an animated land projects no board for it. `ManaSpent.Treasure` counts it over the committed spend. A search that only asks whether a cost is payable ignores it. **Which mana pays** (CR 601.2h): a spell the floating mana covers is paid without a prompt unless its payments differ in how much Treasure mana they spend (`ManaUnitSelection.TreasureSpendVaries`, also for a spell cast while something resolves); then the payment prompt is asked, `ManaUnitDto.Treasure` marks the units, and a plan names them. A program that only names sources has none to name then (`PaymentRequest.FloatingManaPays`). The search still counts equal sources whose mana differs only in the flag together, since it asks only what can be paid; each step keeps its own source's units. A recorded plan keeps the flag. That prompt carries `FloatingChoice` (`PaymentRequest.FloatingChoice`, null at every other): each kind of floating unit that some payment spends and each way to pay with them, from the resolutions `Payment.Validate` accepts, so a client offers the choice without working out rules. The prompt describes the payer's pool, also when another player makes the payer's decisions (CR 724.1).

**Caster of the entering object (CR 601.2i, 400.7d, 603.4).** The committed cast stamps the caster's seat ID beside `WasCast` in `CastStamps`. The object retains it from stack to battlefield. The typed `ConditionDef.SourceWasCastByYou` compares it with the firing's controller both at the event and on resolution. A source that left supplies the stamp of its named object from last known information (CR 608.2h). A copy of a spell has no caster stamp (CR 707.10), and casting a copy of a card stamps the caster as usual (CR 707.12).

**Expend (CR 700.14, #5665 step 2).** As a player spends mana to pay for a spell (CR 601.2h), the trigger manager matches each threshold the payment crosses. It reads the player's committed `ManaSpentOnSpellsThisTurn` and the units just spent. Each match keeps the source and its controller from the payment, so an ability from a permanent sacrificed for an additional cost after the mana was spent still triggers (CR 109.5, 113.7a, 603.2). A source that left during mana activation (CR 601.2g) misses the payment. `BecomeCast` adds the mana to the player's tally and publishes the captured firings through the pending queue (CR 601.2i, 603.3). Reversing the cast drops the captured matches and leaves the tally unchanged (CR 734.1). Activated ability costs and spell copies contribute no mana (CR 707.10). `ResetTurnTrackers` clears each tally at turn start, and a game copy carries it along with any pending or stacked firings. `ExpendTriggerFamily` reads the printed trigger into `TriggerDef.Expend`.

**Attacking and changing form (CR 603.4, 205.1a, 400.7, 514.2).** Nogi's trigger checks the number of Dragons its controller controls at declaration and again on resolution. The resolving ability changes its original battlefield object. It replaces the creature subtypes, sets base power and toughness and grants flying until cleanup. Its other types, color, supertypes, counters, and abilities remain available.

**Cast and draw (CR 601.2i, 603.2, 603.3a, 707.10, #6298).** When a spell finishes being cast, the trigger checks its controller and its card types on the stack, using the face and characteristics as cast. The ability goes above the spell and its controller draws one card when it resolves, subject to draw replacements. A spell copy put directly on the stack does not publish a cast event. The grammar admits this line for artifact, creature and enchantment spells.

**Copy the triggering cast (CR 115.9b, 608.2h, 707.10).** A matched cast frame can retain the exact spell through
`TriggeredAbility.SetTriggeringCastSpell`. Its resolving instruction reads `ResolutionContext.TriggeringCastSpell`, which
can still name a spell whose physical card left the stack or was cast again. `EffectDef.CopySpell.TryResolve` returns
whether the copy reached the stack through `SpellCopier.TryPushCopyAsync`. `EffectDef.CopyTriggeringCastOrDraw` checks the
retained spell's held targets when the trigger resolves and draws once if none is a current permanent or player, or if
the copy could not be made (CR 101.2, 400.7). Changing a target's legality does not change its identity (CR 115.9b).

**Noncreature or Dragon (CR 601.2i, 603.2, 702.73a).** The cast uses the chosen spell face and its effective characteristics. A noncreature kindred spell with changeling meets both alternatives in one cast and causes one firing. Firespitter Whelp's ability deals 1 damage to each opponent of the firing's controller simultaneously without choosing targets, with prevention and replacement applied per recipient (CR 113.7a, 120.4).

**Cast and optionally add a counter (CR 102.3, 122.1a, 400.7, 603.5, 608.2d).**
An opponent or any player casting a spell can trigger the ability. At resolution,
the firing's controller can choose to put one +1/+1 counter on the original
permanent if it is still the same object and the placement is allowed. Counter
replacements apply to the chosen placement, with the firing's controller as
the player who puts the counter.

**A rider on mana is data on the mana, not a record of the mana spent** (#5003 step 2, CR 106.6a, 603.7a). A line "When that mana is spent to cast a creature spell that shares a creature type with your commander, scry 1." is a `TapManaDef` with a `ManaRiderDef` (`Definitions/Frames/ManaRiderDef.cs`); the abilities it builds put a `ManaRider` on each unit of mana they make (`ManaUnit.Rider`), so the rider travels with the mana: the source may leave or change controller before the mana is spent (CR 113.7a). A rider made by `ManaRider.WhenCast` does nothing while the cost is paid. `PayCosts` keeps the riders of the units it spent that trigger on casting (`CastProposal.CastRiders`, one for each unit; no allocation when there are none), and `BecomeCast`, once the spell is on the stack, asks each for its trigger (`ManaRider.CastTrigger`, which reads the spell and the caster) and queues it (`TriggerManager.EnqueuePending`, CR 603.3b). Its source is the object that made the mana and its controller the player who spent it, so a stolen or copied permanent's mana is read for the player who casts. A cast that is reversed (CR 734.1) never reaches `BecomeCast`: no trigger, and the mana is back with its rider. `ManaSpent` holds no rider, because it lasts with the spell and is shared by copies of a game. The scope of the rider is also what payment prefers (`ManaUnitSelection`: mana whose rider applies to the spell is spent first). Another line of the shape ("When you spend this mana to cast a Dragon creature spell, scry 2") is another `ManaRiderDef` beside `ScryWhenCreatureSharesType`, built from the same `ManaRider.WhenCast`; "shares a creature type with" is `CreatureTypes.Share`, the one reading.

When a static ability retains a color as steps and phases end, `Player.EmptyManaPool` keeps each unit of that color with its original source, spend restriction, snow quality and rider. An unexpired duration stays in force. Mana retained past its own expiry empties at the next step or phase boundary without an active retention rule. The boundary reads who controls the active ability at that moment (CR 106.4, 500.5, 611.3a).

An attack ability can give the units it produces `ManaDuration.Turn`. `AddFixedMana` and `AddManaOfChosenColor` carry that duration through mana replacement and deposit. The triggered ability uses the stack, and each resolution of a color choice asks independently (CR 508.3a, 605.1b, 608.2d, 707.10). Automatic payment spends unrestricted ordinary units first, then units that stay for the combat, then units that stay for the turn, when they pay the same cost. The mana payment prompt exposes the duration of selectable units.

### The prompt for what pays part of the total (CR 601.2h, 702.51a, 702.66a, 702.126a; #5985)

`TotalCostPayments.ChooseAsync` asks, for each of delve, improvise and convoke the spell has, which objects pay for one mana each. The list (`Candidates`) holds every object that alone can pay for one mana of what is left; `Max` is the most that can pay together (the assignment's `Paid`; for delve and improvise the generic mana left; with escape, less the cards its cost exiles). So the list can be longer than `Max`, and a client must not assume that choosing every candidate is legal. The prompt carries a `TotalCostPaymentHint` (`ChoiceRequest.PaysPartOfTotal`): what a bot gives (`Recommended`), and `Refusal(picks)`, which `DeclarativeChoice.Check` asks beside the count and duplicate checks. A pick whose objects cannot each pay is refused and the prompt asked again, never trimmed to the ones that can.

`Costs/PartPaymentSearch.cs` is the one search for which objects pay (#5985 step 2): the offer (`ActivateManaAbilities.CanPay`) and the bot's recommendation both ask it, and it asks the mana resolver whether what is left is paid with those objects set aside (CR 601.2g-h). It groups interchangeable objects (same kind, same payer capability, same mana abilities) and chooses how many of each group pay, so it never lists subsets and the resolver is asked a bounded number of questions however many objects there are. A group whose members could each tap for mana to pay what they could pay stays out. `TotalCostPayments.SearchFor` builds it; `BotManaPolicy` says which mana a bot may use in the two tries it makes. The old prefix search (`Plans`, `Offered`) is gone.

### Convoke and the mana it pays (CR 702.51a; #3923)

`Costs/ConvokeAssignment.cs` is the one answer to which mana each creature tapped for convoke pays: {1}, a coloured symbol of its colour, or a hybrid or Phyrexian symbol with a half of its colour (CR 107.4e-f), never {C}, {S} or life. `Costs/PartPaymentSearch.cs` uses that assignment and the mana resolver to find payers for the locked total, reserving chosen objects so a mana ability cannot also use them (CR 601.2f–h).

Once the creatures are chosen, the caster sees a cancellable choice if there are multiple payable remainders with different mana requirements. Each option says what mana is left to pay. The bot and an empty answer take the first option, with remainders the bot's mana sources can pay listed first. The chosen remainder carries into mana payment and the assignment is checked again after mana abilities resolve. What convoke, improvise and delve pay with is held as the objects that were chosen: one that a mana ability moved out of its zone and back is a new object, and the cast is reversed (CR 400.7, 734.1; `ObjectPayment.Nomination`).

A static ability can give the keyword to spells ("Artifact spells you cast have convoke", Chief Engineer). Its definition is a layer 6 grant over `Selector.CardsIn(ZoneType.Stack, ...)`, and `LegacyBoard.CastCharacteristics` reads it for the offer, the choice and the payment (CR 601.2a, 611.3a). That read holds only the spell and the permanents that grant to it, so a definition whose filter asks about anything but the spell and its controller is refused. The grant is read again as costs are paid (CR 601.2h): a spell that lost convoke during mana abilities is reversed, and mana that takes sacrificing the only granter is not counted beside convoke (`TotalCostPayments.GranterNeededBy`).

Where a convoke spell's total has a hybrid or Phyrexian symbol and the caster has a creature to tap, `AnnounceChoices` asks for the nonhybrid cost and the life first (CR 601.2b), lists only announcements that can be paid and takes a single one without asking. The announced mana (`Costs/AnnouncedSymbols.cs`) replaces the symbols before increases, reductions and minimums are applied (CR 601.2f), so Trinisphere counts the mana left after life. Other spells announce nothing and keep their symbols until payment.

## The offer is the dry run of the stages (CR 117.1; #4604)

The priority prompt sets `CastOptionDto.SpendsOtherPermanents` for each way of casting whose
cost can take a permanent. The client shows the option's label before casting, even for one
eligible sacrifice. The label names a lone face-up sacrifice, without making a choice.
`CastOption.WithCosts` reads the alternative price and the additional costs the dry run
actually announced (CR 118.8, 118.9, 601.2b). Shared costs use `ICost.SpendsOtherPermanent`.
Convoke and improvise are optional ways to pay mana (CR 702.51a, 702.126a). The player
can decline to tap anything at the payment prompt. A tap required by the price itself counts,
including a nonmana flashback cost (CR 702.34a).

Every cast and activation stage has a `DryRun`: whether the step has a legal answer now, asking nobody and leaving the game as it was. `OfferDryRun` runs them in order, and what it refuses is not offered (`PriorityLegalActions`, which a person's client and the bots both read). A rule that can refuse a live step goes in that stage and is asked by both, never in the offer code (`OfferJudgesNothingGuardTests`). A cast an effect offers while it resolves (cascade, suspend, a copy of a card) asks `GameContext.WhyNotCastWhileResolving` before asking the player. An offered action that is then refused is a bug (`OfferedIsExecutableInvariant`).

Suspend (CR 116.2f, 702.62) exiles the card as a special action. Its upkeep and last-counter abilities are ordinary exile-zone triggers. `Card.RemoveExileTimeCountersAsync` applies replacements, commits the removal to the current exile object and publishes the last-counter event on a drain. Both triggers keep the exile object's identity through copies. The second ability offers the cast through the shared resolving cast path, and a creature spell cast this way gains haste until its caster loses control of it or its battlefield successor.

`ExileUntilNonlandCastOrHand` exiles cards in library order through the first nonland. The optional cast happens during resolution, uses the mana value of the proposed spell, and still requires any mandatory additional costs (CR 118.9, 406.2, 608.2c, 608.2g). After a declined, cancelled or unavailable cast, the found card goes to hand if it is still the same object in exile. Earlier lands stay in exile.

`DestroyThenExileUntilNonland` uses the same top-of-library walk when its destruction commits a battlefield departure. A destination replacement still counts, and the departure report supplies the permanent's last controller. That player exiles from their library and may cast the first nonland immediately without paying its mana cost. Any uncast cards stay in exile (CR 400.7j, 608.2g–h, 614.6, 701.8). For demonstrate, both bots weigh an additional removal against what the recipient can destroy on their board. Their estimate accounts for the free cast using the public library count.

## Playing a land (CR 116.2a, 305; #4867)

`Majik.Core/Game/LandPlay.cs` is the one judge and the one commit of a land play: the card is a land, it is the player's own main phase with an empty stack and a land play left, and the card is in their hand or a permission in `PlayPermissions.Lands` covers the chosen land face in its current zone. The offer asks it as its dry run, and `PriorityLoop` and the back land face of a modal double-faced card ask it again before anything moves, so a seat that proposes an action the offer never listed is refused. A rule that can refuse a land play goes there; a land is never cast (CR 305.9, the 601.2a stage); `LandPlayGuardTests` fails on a second commit. An effect that puts a land onto the battlefield is not a land play (CR 305.4).

## Hideaway and the cards a permanent hides (CR 702.75a, 406.3, 607.2a; #5662)

`Abilities/Hideaway` is the keyword's enters trigger, registered in `KeywordTriggers` for any permanent (`KeywordEnforcement.BinderTrigger`; the family is `CardText/Families/HideawayKeywordFamily`). It shows the top N cards to the trigger's controller only (`HiddenZoneReveals`, the existing reveal prompt: no client change), takes that player's choice through `RevealAndChoose`, exiles it with `ZoneService.ExileFaceDown`, links it to the permanent (`ResolutionContext.RecordHiddenWith`, read back by `ResolutionContext.ExiledWith`) and puts the rest on the bottom through `Zones/LibraryBottom.PutInRandomOrder`, the one bottom-in-random-order helper (a shuffle from `GameRandomRegistry.ForOrder`, not a zone change). Who may look at a face-down exiled card is `Card.FaceDownExileLookers` and nothing else: snapshots, events and prompts read `MayLookAtFaceDownExile`, and the bot reads no other seat's hidden card. The link is flagged `LooksFollowControl`, so a later controller of the permanent joins the lookers (`Permanent.ChangedControlOnBattlefield`, CR 702.75a); a card that leaves exile stops being face down and loses its lookers. Those who controlled it before the card was exiled are lookers from the start: `PermanentState.PastControllers` is the object's control history, kept in its last known information when it has left (CR 608.2h). `WatcherForTomorrow`'s second line is the `LeavesSelf` trigger with `ReturnExiledToHand`, which returns only the cards the leaving object itself exiled (CR 400.7).

Playing the hidden card (#5662 step 2): `EffectDef.PlayExiledCard(If)` is "You may play the exiled card without paying its mana cost if <condition>" (the access line of the hideaway lands, `CardText/Families/PlayExiledCardActivationFamily`). The condition is asked as the ability resolves (CR 608.2c) by `ConditionDef.Holds`, with "you" the ability's controller and the source as its last known information (CR 608.2h); the costs were paid at activation (CR 602.2b) whether or not it holds. The card is one `ResolutionContext.ExiledWith(source)` returns, the object's own link and never another permanent's (CR 607.2a, 400.7). If several linked cards are playable, the controller chooses the next card to play or stops (CR 607.3, 608.2f–g). The effect rechecks the unplayed linked objects after each attempt. With only one playable card it asks the usual yes/no question. Either offer names a card only to a seat that may look at it. The bot checks the same condition and visible plays before choosing whether to activate. An unviewable card remains unknown to the bot. The legality check and play read the face that would be played while preserving the face-down exile record for other viewers and the move out of exile (CR 406.3a). A spell is cast through `GameContext.CastWhileResolving` with `EffectCast.WithoutPaying()` (timing is waived, CR 608.2g). A land is played through `GameContext.PlayLandWhileResolving`, which judges `LandPlay.WhyNot(..., byEffect: true)`: an effect cannot let a player play a land when it is not their turn (CR 305.3) or when they have no land play left (CR 305.2b), and that part of the effect is ignored; the step and the stack do not matter, and the play counts as the turn's land play. A modal double-faced card whose back is a land is offered as a cast or as that land. What the effect's conditions read is stored once: `TurnState` has each opponent's damage taken this turn (`MostDamageDealtToOneOpponent`, the one a #6301 "was dealt damage this turn" condition reads too) and the creatures each player declared as attackers in any combat (`CreaturesDeclaredAsAttackersBy`, CR 508.1; a creature that entered attacking was not declared and is not counted). Their `ObjectFilter` leaves are `ObjectFilter.LiveOnly`: asked of the live game by `LiveDefinition.Matches` and refused by the layer engine and by the static combat-rule readers (`LiveDefinition.Supports` is false). Rulings relied on: the Windbrisk Heights and Spinerock Knoll rulings (three different creatures declared in any combat; seven damage to one opponent from any sources, the Knoll need not have been on the battlefield); no published ruling covers the land timing, so it is the rules above.

Evercoat Ursine's combat damage trigger uses the same play permission. Its intervening condition checks whether that source incarnation and set of linked abilities has a card in exile both when it triggers and when it resolves (CR 603.4, 607.2a, 707.7). The controller may play one eligible card on each resolution. Other linked cards stay face down and can be played by a later trigger (CR 607.3).

A spell can increase the resolving controller's land-play allowance for the current turn (CR 305.2). The allowance changes before any following spell paragraph resolves (CR 608.2c), and the normal land-play action uses it after resolution. A fork carries each seat's land plays already used and any current turn allowance (CR 305.2a–b). The allowance expires in cleanup, and the tally resets when the next turn begins. CR 305.3 still requires the controller's own turn.

`StaticAdditionalLandPlayDef` contributes one to its current controller's allowance while the source is on the battlefield and has the ability (CR 305.2a, 611.3a). `LandDropTracker` compares the current allowance with the plays already used. A copy gets its own contribution, and a control change transfers the contribution without changing either player's tally.

`StandingZonePlayDef` names the source zone, action, optional type of the proposed face and live condition separately. It registers with `ZonePlayPermissions` while its static ability applies. `PlayPermissions` offers the chosen face through the existing land and spell actions. Land plays spend the turn's allowance (CR 305.2–3, 601.3, 712.9). Coven is checked as the proposal starts using three distinct effective powers (CR 107.1b, 207.2c, 613.4).

`LibraryTopLookDef` grants the visibility that the text specifies. The priority offer covers the acting player and the seat view exposes a private look to that player alone. During a proposal, the next library top waits for the existing visibility scope to close (CR 401.5).

## Choosing cards to exile from graveyards

`EffectDef.EachPlayerExiles` describes who chooses, which of their zones supplies the card, whether they may decline, and whether to record the exile. `EachPlayer` collects the opponents' choices in APNAP order and shows each chooser the earlier public picks (CR 101.4). One zone move commits their choices together. A separate instruction then offers the ability's controller their own choice (CR 109.5, 608.2c–d).

`ResolutionContext.RecordExiledWith` records the committed exile object under the resolving ability's source incarnation and copy-effect stamp (CR 400.7, 607.2a, 707.7, 707.10b). A redirected move contributes no object (CR 614.6). The linked reader uses `ResolutionContext.ExiledWith` to obtain the cards still in exile, including cards from both instructions and any copies of the activation. A commander that moved on to the command zone is no longer in that result (CR 903.9a).

## Ordered creature counts (CR 119.9, 121.2, 608.2c, 608.2h)

Shamanic Revelation's two printed paragraphs form one targetless `EffectDef.Sequence`. The draw fixes its count of creatures the spell's controller controls, then processes the individual draws and their replacements. The life-gain instruction counts again using the creatures' current controllers and effective power. `QuantityDef.Scaled` multiplies the qualifying count by four and sends the total through one life-gain replacement. The two paragraphs have separate proofs and must be present together in their printed order for the family to read either one.

## Turning a face-down permanent face up (CR 116.2b, 701.40b, 708.7; #3914)

Reality Shift combines the shared exile instruction with an instruction for the target's controller. After exile, the spell reads the same battlefield object's controller from last known information. If the target stays on the battlefield, it uses the current controller (CR 608.2c, 608.2h). Manifest puts that player's top card through the awaited entry transaction, so the affected player can answer any entry choice and a redirected move keeps the underlying card (CR 616.1, 701.40).

The client presents each offered cost to the controller, including when turning face up is the only available action. Cancelling payment leaves that player with priority and the card hidden. After a successful turn-up, the public `PermanentTurnedFaceUp` payload links `faceDownId` to `cardId`. Use that link to keep selection, combat, and attachments on the same permanent. Revealing a departing card does not send this event.

Saved commands rebind the permanent and payment route on the rebuilt prompt. Old command and bot decision tags still deserialize. As with other rules changes, recovery requires the same engine build. An old activation on the stack cannot be resumed as a special action.

A special action, not an ability: `Majik.Core/Game/TurnFaceUp.cs` is the one query that offers it, rechecks it as it is taken and pays for it, as `RoomDoor` does for a Room's door. Its controller takes it any time they have priority (no sorcery window, so also off their own turn and over a spell on the stack), pays the cost, and the permanent is face up at once: no stack entry, nothing to respond to, the same object (CR 708.8). `PermanentTurnedFaceUp` then tells the abilities that trigger on it, whichever way it was turned (this action, or an effect such as Hauntwoods Shrieker's through `Permanent.TurnFaceUp`); the triggers go on the stack before the actor gets priority again (CR 117.3c, 117.5). A manifested or cloaked creature card is itself the face-down permanent, so turning it up changes what it shows and not which object it is (CR 708.8); `ManifestedCreature` stands only for the entry replacements judge and for a card that is no creature card. The permanent has no ability for it, so an effect that removes its abilities does not take it away (CR 708.2a). Today's routes are manifest, manifest dread and cloak (`Permanent.TurnUpManaCost`: the mana cost of the creature card it is; a card with no mana cost has an unpayable cost, CR 118.6); a Morph or Disguise route adds a `TurnFaceUp` offer, not a second way to turn up. On the wire it is `LegalActionsDto.TurnFaceUpOptions` answered by `TurnFaceUpCommand`, recorded and replayed with the way it was offered, like `UnlockDoorCommand`; for the bots, `PriorityAction.TurnFaceUp` comes from the same shared offers.

The affordability check and payment both reserve the face-down permanent, so a mana ability can sacrifice another eligible permanent and leave this one available to turn face up (CR 116.2b, 605.3a). A stale choice or unsuccessful payment reports the rejection to the acting seat through the priority action's usual notice.

A Morph card's turn-up price is data (CR 702.37a, #5977): `Definitions/Frames/FaceDownCastDef` holds the kind and one fixed mana price, and `Abilities/FaceDownCastAbility` is the static ability that carries it. A definition card gets it from the frame and any other build from `KeywordBinder`, which reads the printed line (the card data's keyword list has no price); a face-up copy has its own and a face-down object none (CR 707.2, 708.2). X and nonmana prices are not read (#5982). Nothing turns a permanent up from it yet (#5980), so every card that prints Morph stays refused (#5981).

Casting it face down (CR 702.37c, 708.2-4; #5979) is `Costs/FaceDownCastCost`, one more `IFaceCastCost`: the {3} is an alternative cost, and the spell is `SpellFace.FaceDown`, a 2/2 creature with no name, mana cost, colour, subtype or ability. `CastOptions` offers it (kind `Morph`) from the hand, under an unpriced permission that covers the face-down spell and while an effect that lets it be cast for its own costs resolves (CR 702.37c), never for a cast without paying the mana cost (CR 118.9a). Timing, permissions, restrictions and cost changes read that face, through `Card.ReadAsFace` before the proposal and the spell itself after it. `ProposeTheSpell` conceals the card before the stack entry or the move can be observed, under one alias kept to the battlefield; a cancelled cast gives the card back unrevealed, and leaving the stack for anywhere else reveals it (CR 708.9). A rules copy is an anonymous object with no card behind it.

## Cancelling a cast or activation (CR 601.2, 602.2b, 734.1)

`CancelCastCommand` (the one command, for casts and activations) backs out and rewinds: nothing is paid or tapped, nothing goes on the stack, no "cast"/"activated" event, and `PriorityLoop` asks the same player again. `RemoteAgent` lists it only at prompts that come before costs are paid:

- a **cast's** modes, X and targets (`Stack.BeingCast`) and its mana payment;
- a **non-mana activated or loyalty ability's** targets and X (and modes, should one be announced at activation), while `GameContext.ActivatingPlayer` is the player (set by `TurnDriver` through `GameContext.BeginActivation`, ended before the mana step), then its sacrifice-cost and mana prompts;
- never at **resolution-time** prompts (an ability or spell choosing on resolution, X at resolution, an upkeep payment) or a **triggered** ability's targets (CR 603.3d).

A printed fixed-mana ability that sacrifices its nontoken source records the game before paying that ability's costs. Reversing it restores the same permanent, including its controller, counters and attachments, returns its activation price, and withdraws its mana and waiting triggers (CR 400.7, 734.1). The journal takes activations back in reverse order. It leaves a sacrifice in place if restoring the checkpoint would also undo a library change or a later activation that must stay.

Dispatchers that collect targets must not swallow `CastCancelledException` as an illegal action (it is an `InvalidOperationException`): rethrow it so `PriorityLoop` sees it. Bots (`IPlayerAgent`s that are not `RemoteAgent`) never send it.

## Reselecting who a creature attacks (CR 508.7)

`AttackReselection.Offers.OfferAsync` is the one place an attack is moved; `ReselectAttack` is its effect. The `Attack`
record keeps the player or permanent chosen at the declaration (`DeclaredTarget`, CR 508.7a): questions about
who was attacked read it, questions about the defending player now read `Target` (CR 508.5). No attack trigger,
cost, restriction or requirement applies to the new choice (508.7b). An entry that only triggers in one step is
`TriggerDef.EntersSelfDuringStep`; with this instruction it is a row of its own events in the trigger product
(`ReselectAttackRow`). A player who leaves while the question is open leaves at once (CR 104.3a, 800.4a): the
question is asked again of what is left, or dropped when the chooser left. A bot aims and answers through `AttackReselectionPolicy`.

## Abilities + effects

Fixed spells that create one to ten identical creature tokens use the same typed token creation effect as entry and death triggers: no colour to five, an artifact or enchantment creature, one to three creature types and the keywords a token is bound with (CR 105.2b, 105.2c, 111.3, 111.4). A trigger about the source itself (enters, dies, attacks, enters or attacks, deals combat damage to a player) creates the same shapes, without a quoted ability, a condition or a choice (`SelfTriggerCreatureTokenPartition`; CR 603.6a, 603.6c, 508.3a, 510.2). Other triggered tokens keep the narrower shape (one colour, one or two subtypes, at most two tokens) until their own games play more. The spell's controller creates the cohort as one event after token replacements, including when the spell is a copy controlled by another player (CR 111.2–4, 608.2c, 614.16, 701.7a, 707.10).
Several token clauses governed by one “create” use the single-kind readers and one creation intent. Resolution reads every quantity first, then applies replacements to the whole creation before building entrants (CR 608.2h, 614.5, 614.16). Each token's types and abilities are set before it enters. All entrants from the instruction share the same move, so an individual entry trigger sees each matching permanent and a “one or more” trigger sees one event (CR 603.2c, 603.6a, 701.7a). The affected player chooses the order when a multiplier and an additional token can produce different results (CR 616.1).

Clifftop Lookout's enter effect reveals the library through the first land to all seats (CR 701.20a). The awaited move keeps that land tapped and applies its entry replacements. The other revealed cards go to the bottom in seeded random order without changing zones. If there is no land, every revealed card goes to the bottom (CR 110.5b, 401.4, 608.2c, 609.3, 614.12).

An owned self-entry trigger can use `SearchForLands` to find up to two basic lands. The search moves the chosen lands onto the battlefield tapped as one event and shuffles once even if none are found (CR 701.23b, 701.23h, 701.24a). A Dragon entry can return the resolving ability's source to its owner's hand. This move requires the original source object to still be on the battlefield (CR 400.3, 400.7). The whole-line reader reserves the non-self entry form spelled “When” for this exact Dragon-return frame (CR 603.1, 603.6a).

A private top-library creature selection shows only the looked-at cards to the firing's controller. The chooser may put one creature that has any of the listed subtypes onto the battlefield through the awaited move. Changeling counts as every creature subtype (CR 702.73a). The self-attack row reads and writes the same instruction inside a quoted grant. Declaring the bearer as an attacker fires its trigger. The selected creature enters without becoming an attacker (CR 508.3a, 508.4). The selected card's visibility follows its actual destination. The other looked-at objects go to the bottom in seeded random order (CR 400.7, 401.4, 603.3a, 608.2c, 701.20e).

`DestroyTargetFamily` reads Brontodon's whole `{1}, Sacrifice this creature` activation. The activation chooses one artifact or enchantment permanent, pays mana and sacrifices the source during announcement, then rechecks the target before the shared, awaited `EffectDef.Destroy` applies destruction and its replacements (CR 602.2b, 608.2b, 701.8).

A filtered enters trigger can create one creature token with printed power, toughness, colour and subtype, optionally with flying (#6546, CR 111.2, 111.3, 603.6a). `CreatureTokenEffectFamily` reads those characteristics into `EffectDef.CreateCreatureTokens`. The effect names the token after its subtypes followed by “Token” (CR 111.4). The proved frame watches for a nontoken creature of the printed kind under its controller. The firing keeps that controller after its source leaves. `TokenFactory.CreateOnBattlefieldAsync` processes the creation replacement and the token's entry (CR 113.7a, 603.3a, 614.16, 701.7a).

A creature token can be created with one typed ability of its own, printed in quotes: `EffectDef.CreateCreatureTokens.Abilities` (CR 111.3, 707.2). It is a triggered or activated frame with no link, bound to each token made, so a doubled token, a copy and a populated token have it, and "loses all abilities" removes it. `QuotedAbility` reads the quote against a card that stands for the token, whole or not at all. The abilities written so far are the token's unrestricted fixed self-pump activation and "When this token dies, create [a token]." whose token has at most that activation, printed in single quotes inside the double ones, so a quote is at most two levels deep (CR 603.6c, 700.4). They are proved on a death that makes one token (`SelfDeathAbilityTokenPartition`) and on a landfall (`LandfallCreatureTokenPartition`: one or two tokens of one or two creature types with no keyword, flying or defender; CR 603.6a, 603.2c). A line that ends in a quote has its full stop inside the quote.

`CreateCreatureTokens` carries a printed name and the legendary supertype into the factory's token specification and the resulting copiable values (CR 111.4, 205.4, 707.2). A following instruction to grant haste until end of turn applies a continuous effect to each current object from the committed creation batch. Copies inherit the token's characteristics and intrinsic abilities (CR 400.7, 611.2c, 707.2). The batch finishes resolving before each controller makes any required legend choice (CR 704.4, 704.5j).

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

Legacy spell, activated and triggered effects await the same primitive before
continuing. The draw step supplies its turn context (CR 504.1). The refused
legacy Chromatic Sphere binding supplies the off-stack activation context
until its classification is corrected (CR 605.1a, 605.3b, #4695). The draw loop
stops for a seat that leaves during a choice (CR 800.4a).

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

The product of the triggered rows has both heads (`WatchedCombatDamageRow`, `GroupCombatDamageRow`). `TriggerDef.ObjectHitsAPlayer` fires once for each creature the noun names as it deals combat damage to a player or to an opponent; `TriggerDef.YourCreaturesHitAPlayer` fires once for each player hit at one time. Both name "that player". A singular hit can also supply the amount of its damage to an instruction in the product (CR 102.3, 109.5, 510.2, 603.2c, 608.2h).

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
`DamageFunnel.RecipientKindsOf` reads the current types (CR 613.1d, 712.6d). One `DamageIntent` names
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

A spell may repeat an optional battlefield target requirement once for each opponent. After modes, the cast expands that requirement in seat order and offers each opponent's current permanents through the regular target prompt. The announced layout keeps the seat IDs and empty positions through a copy or fork. Each position rechecks its own controller, even if the permanent moved to another opponent's control. When another player controls the copy, a position kept for someone who is no opponent of theirs names the opponent the layout lacks, usually the original's caster (CR 109.5, 707.10c). The legal picks come together in the printed slot before the instruction resolves (CR 115.3, 601.2c, 608.2b, 701.8a, 707.10, 800.4a).

The target phrase reader builds a battlefield selector from the printed terms in `TargetSpec`. `TargetEvaluator` uses that selector to offer the choice and check it again on resolution (CR 601.2c, 602.2b, 608.2b). A status before a creature subtype list applies to the whole list. A list of statuses shares the noun that follows it. In "artifact creature or black creature", each branch keeps its own restriction. In "Saga or enchantment creature you control", either branch must be under the chooser's control. The reader refuses mixed nouns when it cannot establish the scope of a status or a trailing characteristic. A trailing "you control" or "an opponent controls" applies to every alternative ("Human or artifact an opponent controls", CR 102.2, 109.5); "an opponent" is a player on another side, never a teammate (CR 102.3). "You don't control" is a different filter (not you). Mana value ("or greater", "or less", exact), toughness, "non..." types and colours, "nontoken", "nonlegendary", "multicolored" and "monocolored" are read too; mana value after "creature or planeswalker" qualifies both. "Destroy" and "exile" with chosen targets are `DestroyEffectFamily` and `ExileEffectFamily`; `TargetedRemovalSpellFamily` is their spell line.

Decimate requires four declarations, and the same artifact creature can fill both the artifact and creature slots.
After checking each slot's legality, the spell destroys the surviving objects simultaneously, with one attempt per
object (CR 115.3, 601.2c, 608.2b, 608.2f).

A typed target in your graveyard uses `Selector.CardsIn` with ownership outside the type and subtype alternatives. `TargetEvaluator` reads the chooser's graveyard and rechecks the held object on resolution (CR 109.5, 400.7, 608.2b). A mana value limit defined by the ability is a quantity. The evaluator reads it once per offer and reads it again at resolution. When the limit is the source's power, it reads that incarnation's current or last known power (CR 113.7a, 603.3d, 608.2b). A cost with an announced X retains that choice (CR 107.3, 601.2b). Returning that card to hand uses the same awaited zone move as other resolution effects. Paying a tap and sacrifice cost can move the source before that target is returned (CR 113.7a, 602.2b, 701.21a).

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

A static ability can give one quoted triggered ability to a battlefield group or to the attached permanent, beside marker keywords and one power and toughness change (`AbilityDef.Static` with `AbilityChange.AddAbilities`; CR 611.3a, 613.1f). `AbilityGrant` gives and takes it as the layers change who is affected, one trigger for each grant (CR 113.2c), and the permanent's controller controls it (CR 113.8, 603.3a). The granted trigger is matched on the board before a departure, so a granted "dies" trigger looks back (CR 603.10a). The `static-grant` family reads the group form (`<group> have "<quoted trigger>"`, with a change and keywords before the quote), and the attached form (`Enchanted creature has "..."` on an Aura, `Equipped creature has "..."` on an Equipment that is no creature, with `gets +N/+M and has ...`; CR 301.5, 303.4). The other attached subjects (permanent, artifact, land) are not read. A `TriggeredAbilityDef` uses the stack and is no mana ability, so a payment's projection treats granting one as adding no mana ability and no haste (CR 605.1b). A quote that names its granter (CR 201.5a) holds `Affected.Granter`: the grant gives each instance the granter's object (`TriggerProgram.FrameProgram.Granter`), which is affected only while that same object is on the battlefield (CR 400.7). The reader marks the card's name in the quote and keeps the reading only if the frame uses the reference. A frame that names the granter and is not granted by a static ability is refused.

Sublime Archangel uses the same battlefield grant lifecycle for other creatures its controller controls. Its printed exalted and each granted instance use `Exalted.Build`, which checks the declaration for exactly one attacker and builds one trigger per bearer (CR 506.5, 508.1m, 702.83).

Evolve uses the single-creature entry watch and the same size comparison as a printed intervening condition (CR 603.4, 702.100a). The comparison reads each object's layered power and toughness, or the exact object's last battlefield values after departure or phasing (CR 400.7, 608.2h, 702.26b). Power and toughness compare independently at each check. Each printed or granted instance goes through `KeywordTriggers`. A typed static group grant installs the keyword's trigger on each bearer through `GrantedAbility.Keyword` (CR 613.1f, 702.100d). The internal evolve event follows a successful counter placement from that keyword's resolution, once even when a replacement increases the number of counters (CR 614.6, 702.100b).

Each printed or granted Prowess instance has a separate battlefield trigger (CR 702.108). The printed binder counts occurrences and fills any deficit after checking the factory bindings. The definition materializer builds a trigger for each keyword entry, and token copies keep the intrinsic instances (CR 111.4, 613.1f, 707.2). Each firing names its source object so its layer 7c bonus applies only to that object and expires in cleanup (CR 400.7, 514.2, 613.4c). An explicit simulation stack snapshot carries each firing with its source and controller (CR 603.3a).

Exalted requires exactly one declared attacker in the combat. The source's current controller must control that attacker (CR 506.5, 508.4, 702.83). Each firing records that attacker's object reference. It gives that object +1/+1 through cleanup even if the creature left combat or the trigger's source left the battlefield (CR 113.7a, 514.2, 611.2c). A game copy rebinds the firing to its own attacker. A creature that returns to the battlefield after a zone change has a new object reference (CR 400.7).

`TriggerDef.ObjectAttacks` reads the attacking permanent's effective characteristics and controller at its declaration (CR 109.5, 508.3a, 613.1d). Each matching declaration retains that attacker and the firing's controller. A subsequent change to the attacker or source does not change that firing (CR 400.7, 603.3a, 113.7a). A permanent put into combat attacking does not declare an attack (CR 508.4).

### Several instructions in one line

`OrderedSteps` (`CardText/Families`) reads and renders lines such as "you draw two cards and lose 2 life" and "target player loses 3 life and you gain 3 life" (CR 608.2c). Each instruction uses its own reader. `OrderedSteps` finds the cuts at conjunctions, list commas and sentence boundaries, and rejects ambiguous divisions. The resulting `EffectDef.Instructions` keeps the printed form in `Joins` and `Subjects` alongside the ordered effects.

The spell reader uses `OrderedSteps.Independent`. The trigger and activation readers use `JoinedInstructionSteps` to admit independent instructions that their shared rows support in that host. An activation supplies its source after accounting for the costs. A later "it" can refer to a source already established by the frame or an earlier step. `EffectDef.LoseLife` uses the same life-loss path as a standalone instruction (CR 119.3). State-based actions and waiting triggers are handled after resolution (CR 603.3, 704.3).

A spell paragraph can include one fixed divided-damage step and a separate pair of mandatory tap targets. The damage and tap steps declare their own slots, and a permanent can be in both groups (CR 115.3, 601.2c–d). Only the damage slot contributes to the division. Later instructions resolve in printed order whenever at least one target across the spell is still legal (CR 608.2b–c). A copy keeps the share for each announced position when either group is retargeted (CR 115.7f, 707.10).

A fixed draw followed by an optional hand entry uses two ordered effects (CR 121.2, 608.2c). Each draw runs through the draw replacement path before the entry asks about the current hand. A printed "up to" limit uses one private selection and a simultaneous move (CR 603.6a, 614.12). Both prompts state the card kind, whether it enters tapped, and that the player may choose none. The activated row reads a single draw and a single optional land with either a sentence break or ", then". Bots spend floating mana or activate at an opponent’s end step, and prefer a land that provides a color their lands cannot already produce.

### Protection from a chosen quality

"Protection from the color of your choice" (with colorless or artifacts where printed) is asked of its chooser as the spell or ability resolves, never at announcement and never defaulted (CR 608.2d, 702.16). `Effects/ChosenProtection.GrantChosenAsync` asks once for all recipients still on the battlefield; with none, it asks nothing (CR 608.2b). Bots answer through `ProtectionChoicePolicy`. `ChosenProtectionGuardTests` fails on a default picker or a cast mode.

### Sharing keyword abilities until end of turn

`EffectDef.ShareKeywords` reads the effective abilities of its donors once as the instruction resolves (CR 608.2h, 613.1f). It then grants the distinct abilities to the recipients selected at that point (CR 611.2c). Ordinary keywords and landwalk variants use their existing markers. Qualified hexproof retains its marker, and each protection quality becomes its own typed grant (CR 702.11, 702.14, 702.16). The grants follow each recipient through control changes and expire at cleanup or when the recipient becomes a new object (CR 400.7, 514.2).

### Casting from a single exile event

`ExileTopOfEachLibraryAndCastSpells` exiles the top card of each remaining player's library simultaneously. The trigger's controller can name the next spell to cast from that event's face-up exiled objects or stop. The shared casting pipeline checks the proposed face and any mandatory costs. Each cast can change the available targets and costs for the next offer. The permission ends with the resolution, and uncast cards stay in exile (CR 118.9, 400.7, 406.2, 608.2g, 709.3, 716.3).

### Tokens counted per opponent

A token instruction can count each remaining opponent of the resolving controller (CR 102.2, 109.5, 608.2h, 800.4a).
Multiply that count by the printed number per opponent and create one batch for the controller (CR 111.2, 701.7a).
Apply creation replacements to that batch. The token description uses the same reader as an ordinary creature token.
Spells, Saga chapters and supported trigger frames use this count for unconditional creation.

### Tokens counted from a combat hit

The triggered product binds "create that many" when its event supplies the actual damage dealt to a player in one
hit and can make a new token batch. This covers the source's own hit, a single matching creature's hit, and the
hit by a creature the source enchants or equips (CR 120.4, 301.5f, 303.4m, 510.2, 603.2c). The attachment's
controller owns its firing. First-strike and regular combat damage each supply their own amount (CR 510.4, 603.3a).

`EffectDef.CreateCreatureTokens` and `EffectDef.CreatePredefinedTokens` each evaluate
`QuantityDef.TriggeringCombatDamage` once and use the normal token creation path. The controller receives one batch
with the printed characteristics, abilities and tapped state. Token replacements act on that batch before entry
(CR 111.2–4, 111.10, 614.16). Both kinds of batch use an awaited replacement order. A departure withdraws
the offer and the order is rebuilt for a surviving creator (CR 616.1, 800.4a).

### Life gain and an optional return after an equipped hit

The Equipment's controller gains life and may return the announced creature card after a positive combat hit to a player
(CR 301.5f, 510.2, 603.3a). At announcement that controller chooses zero or one creature card from their graveyard
(CR 603.3d). Zero targets leaves the life gain intact. A sole target that left the graveyard makes the whole ability
fail to resolve (CR 400.7, 608.2b). If the target remains legal, the life gain happens first and the return step asks
whether to move that card to hand (CR 608.2c–d). Moving or losing the Equipment after announcement has no effect on
the firing (CR 113.7a).

### Amounts captured by damage and life triggers

The damage funnel captures one positive total per recipient for damage-received triggers, and one per source for
unqualified damage-dealt triggers. Each combat damage step is a separate event, and combat damage to a player still
fires per player hit (CR 120.4, 510.2, 603.2c). The totals use the damage left after replacement and prevention.
A life-gain trigger keeps the amount actually gained from its event (CR 119.9, 614.6).

Each firing carries its own amount through target choice and resolution. “That much” and “that many” bind only
to the kind of event the trigger supplies. The firing retains its controller and source identity even when
lethal damage removes that source before the trigger goes on the stack (CR 113.7a, 603.3a, 608.2h).

When an attachment watches its creature hit a player, the firing also retains the creature if the instruction
has it deal that damage. The damaged player identifies whose creatures the instruction can affect. The trigger
belongs to the attachment's controller (CR 301.5f, 303.4m, 603.3a, 608.2h).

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

**Linked exile** (CR 607.2a). A line that reads "the exiled card" (a family with `IReadsExiled`) and the line that exiles are linked by the face, not by the word: `CardText/ExileLinkage` marks supported exile instructions in triggered and activated frames with `ForLinked`. The generator refuses a face with a linked reader and no recording line, or with any other printed exile (another sentence, a cost, a replacement) that no effect records. An unmarked exile records nothing. The link is `ExileLinks`, keyed by the object of the ability (CR 400.7) and its copy effect; `ResolutionContext.ExiledWith` reads the cards still in exile. `EffectDef.ReturnExiledToBattlefield` returns them to their owners in one entry. A static ability reads the cards as `ObjectFilter.ExiledWithIt`, `Quantity.OfLastExiled` and `TypeChange.CreatureTypesOfLastExiled`: the last one still in exile that the words describe, with its values there (a characteristic-defining ability included, CR 604.3). The layer board carries them on the permanent (`BoardObject.ExiledWithIt`) and the live service asks `ExiledWithActiveAbilities()`; a recorded or forgotten link drops the cached characteristics.

`EffectDef.ExileThenReturn` exiles every permanent it names at once and returns the cards that are then in exile, at once or by one delayed ability at the next end step (`ExileAndReturn`, `TriggerProgram.NextEndStepReturnProgram`). A token never returns (CR 111.7), and neither does a card a replacement sent elsewhere (CR 614.6) or one that left exile meanwhile (CR 603.7c). The entry is one `PutOntoBattlefieldAsync` of all of them, so each sees the others enter (CR 603.6a) and a counter is on the permanent as it enters (CR 122.6). `ExileReturnPhrase` is the one reader of the words; other frames use it. A trigger whose instruction is this, on a target, is the `exile-return` row of the trigger product (`ExileReturnRow`): the targets are chosen as the ability goes on the stack (CR 603.3d) and "you may" is asked as it resolves (CR 603.5). A card whose front face is an instant or sorcery stays in exile: no move puts such a card onto the battlefield (CR 304.4, 307.4, 712.11b, `ZoneService.CanProposeMove`).

`EffectDef.PutOwnedCommander` offers only the resolving controller's designated commanders currently in their command zone (CR 608.2d, 903.3). It checks the selected incarnation after the prompt and waits for the move and its replacements. The haste grant and delayed return use the committed battlefield incarnation (CR 400.7, 614.6). Command-zone tax counts casts from that zone (CR 903.8).

Each fixed Bushido instance watches the whole blockers declaration (CR 509.3a, 509.3c, 702.45). An effect that puts a creature onto the battlefield blocking can trigger the attacker's Bushido when it first becomes blocked. Each firing records its bearer's battlefield object and applies its own +N/+N through cleanup, including when the same object leaves combat or changes controller (CR 400.7, 506.4, 514.2). Game copies carry both waiting and stacked firings. Printed numbers and their multiplicity are copiable values. Layer 6 grants add independent instances (CR 613.1f, 707.2).

A keyword that is a triggered ability built from its bearer alone (melee, exalted, battle cry) is built only through `KeywordTriggers`. The binder, a definition's keyword line and its copies, `GrantedAbility.Keyword`, a timed or conditional `GrantKeywords`, all read that one map, so each of those routes gives the trigger with the keyword (CR 613.1f, 707.2). A layer part that only adds the keyword's name (`AbilityEffects.GrantUntilEndOfTurn`, `Grant`, `AbilityChange.AddKeywords`) gives a marker and no trigger, so a card must not grant one of these keywords that way (Majik-Gaming/majik#4034). Melee counts the opponents a creature was declared attacking from `CombatState.OpponentsAttackedBy`: players, not their planeswalkers or battles, and not creatures put onto the battlefield attacking, in this combat only (CR 508.4, 508.6, 511.3, 702.121a). A new combat keyword of this shape adds a row to the map, not a route.

Fixed Soulshift uses the numbered `KeywordTriggers` entry (CR 702.46). Its copiable `ThisLeavesTheBattlefield.Dies` condition uses the bearer and controller immediately before an actual move to the graveyard (CR 603.3a, 603.10a). Each instance chooses one Spirit card from that controller's graveyard as it goes on the stack. The bearer can be chosen if its new graveyard object qualifies. Resolution rechecks that object before asking whether to return it (CR 400.7, 603.3d, 603.5, 608.2b).

An optional amount paid during resolution uses the ordinary payment plan for the chosen amount of the printed color. Declining produces no receipt. Acknowledging a zero payment completes the action (CR 118.3a, 118.5). A typed reflexive trigger queues a separate firing with the payment amount and the creator's original source and controller. Its target is chosen as it goes on the stack, and a copy can keep or change that target while carrying the original payment (CR 603.7e, 603.12, 707.10).

A battlefield-to-graveyard self-return trigger keeps the source's departing reference. The return finds the immediate graveyard object of that move and puts it in its owner's hand (CR 400.3, 400.7e, 603.6c). A token can fire the trigger before state-based actions remove it (CR 111.7).

A creature's own "as long as" static is `ConditionalSelfStaticFamily` (`conditional-self-static`): an `AbilityDef.Static` over `Selector.SourceMatching(condition)` with the power and toughness change, the keywords and at most one quoted triggered ability, in either word order (CR 604.1, 611.3a, 613.1f). The condition is decided when the effect's first part applies, and a false condition leaves the ability in place (CR 613.6, 611.3a). A line whose condition reads power, toughness, abilities or a supertype, or whose quote is not read whole, stays unread. The source can also become "a [creature type] with base power and toughness N/M" with keywords and a quoted activation that pumps a group (partition `animation`): `TypeChange.Remove` of every creature type and `TypeChange.Add` of the printed one keep every other type and subtype (CR 205.1a, 205.1b), in layer 4, with the base power and toughness in 7b and the abilities in 6 (CR 613.6). The line is read only where the card says it loses all other creature types, and only for a quote the source writer can write (mana cost alone, a group pump until end of turn). The granted ability is built by `GrantedAbility.Activated`, as for a group's quoted activation. "You control your commander" is `ConditionDef.YouControlYourCommander`: a permanent you control that you own and that is a commander (CR 903.3); it can also be asked of a player who is casting a spell. "Two or more nonland permanents entered the battlefield under your control this turn" (Celebration, CR 207.2c) is `ConditionDef.NonlandPermanentsEnteredUnderYourControl`, a count of entries in `TurnState` (CR 400.7, 110.2). `ZoneService` records it once for each event, after the entrants are on the battlefield and before grants are reconciled or any arrival is matched, judging each entrant's types on the new board (CR 613); a condition asked as a triggered ability's "if" therefore sees the entry that matched it (CR 603.4). Use it, not `PermanentsEnteredThisTurn`, which is a set of objects, wherever entries are counted.

A card definition's triggered ability is `TriggeredAbilityDef(TriggerDef when, EffectDef effect, targets)` (CR 603.1). The `TriggerDef` cases are the printed conditions (it enters, it attacks, it deals combat damage to an opponent, your creatures deal combat damage to a player, one of your steps begins); a new condition adds a case there, not a factory. A target phrase bounded by "mana value X or less" uses `Selector.Described(phrase, QuantityDef)`, which counts X as the target is chosen and again as the ability resolves (CR 601.2c, 603.3d, 608.2b). A delayed triggered ability that waits only for the rest of the turn sets `ExpiresAtCleanup` (CR 603.7b).

A combat hit on you names the exact creature that dealt it (CR 510.2, 603.2c). A destruction instruction using that creature has no target, follows it through a control change and loses it when it changes zones (CR 115.1d, 400.7). A turn-scoped firing carries its own dealer across copies and forks. A separate token instruction runs even when the dealer is gone or indestructible (CR 608.2c). A bot casts such a spell once it has declared its blocks, when it will survive a hit that comes through, and keeps a second copy while one is watching.

A self-entry or declared-attack goad trigger announces one unrestricted creature target through the trigger drain (CR 115, 603.3d). After the target recheck, the typed goad effect applies that slot through the game's shared goad designation until the firing controller's next turn (CR 608.2b, 701.15). A creature entering attacking has an entry, but makes no attack declaration (CR 508.4).

A creature's entry trigger can goad the entrant and one creature an opponent controls for as long as the resolving
controller controls the entrant (CR 603.3d, 608.2b, 611.2b). The target must still be legal for either designation to
start. Control of the entrant that was lost and regained while the ability waited on the stack starts neither (CR 611.2b).
In a copy another player controls (CR 707.10), only that player's own period of control counts (`DurationHistory.ForCopy`).
The game tracks each conditional duration in its existing goad state. A seat still contributes only one set of
combat requirements when multiple durations apply (CR 701.15).

"Whenever a goaded creature attacks" is `TriggerDef.ObjectAttacks` for any player's creature that is goaded as it is declared: one firing for each, never re-asked at resolution (CR 508.3a, 603.2c, 701.15). "It deals N damage to its controller" uses that creature as the dealer and reads its controller as the ability resolves, or its last known controller (`Affected.TriggeringPermanentController`, CR 608.2h).

A Vehicle's attack trigger can announce one target, create a cohort, then deal damage from a live subtype count. The sole target must still be legal before either instruction runs. The entry batch completes before the damage instruction counts the firing controller's permanents (CR 603.3d, 608.2b–c, 608.2h).

A resolved Raging Ravine animation grants one attack trigger through `AbilityEffects.Gains` in layer 6 (CR 113.2c, 613.1f). Each grant applies to the animated object's incarnation. Cleanup ends the grants and the animation (CR 514.2). An already pending trigger keeps its source reference and resolves independently. The legacy quoted attack binder uses the same grant lifecycle.

A resolving entry trigger can borrow one opposing creature, untap it, and grant keywords and a quoted trigger for the turn. The control change and the later instructions use the original legal target slot (CR 608.2b–c, 611.2c). The quote is read as an ability of that creature and registered through the same layer-6 grant. Its combat hit supplies the damage actually dealt to a player and the bearer’s controller at the time of the hit. That controller creates the tapped Treasure batch through the usual token replacements (CR 510.2, 603.3a, 614.16).

The shared `Triggers` builders declare when a zone-change condition reads the game. After replacements and entry choices determine the actual moves, `TriggerManager` matches battlefield departures, graveyard departures, sacrifices and visible objects moving to a hand or library on the intact board (CR 603.10a). It checks the effective printed, copied and granted abilities in their functional zones and retains each matching occurrence, its captured values, source object and controller (CR 113.6, 603.3a, 613.1f, 707.2). Ordinary abilities and graveyard-from-anywhere abilities match after every object moves (CR 603.6a, 603.6c). A token retains its intrinsic text until state-based actions remove it (CR 111.7). A one-shot delayed ability's controller chooses among simultaneous matching occurrences (CR 603.7b). A move contributed by a replacement belongs to the same event on both move paths (CR 614.6). A “one or more” ability fires once for simultaneous qualifying moves and again for a separate event, even before anyone receives priority (CR 603.2c). Each move retains the players who could see the departing object, including public library reveals, private looks and hand reveals (CR 603.10a). Firings are published with the move and go on the stack at the usual priority boundary. An intervening condition is checked at trigger time using the new occurrence's source and controller. The resolution check uses those same captured values (CR 603.3a, 603.4).

"Whenever [~ or] [a/another] [permanent] dies", "... is put into a graveyard from the battlefield", "... leaves the battlefield", "Whenever one or more [other] [permanents] die" (once for those that leave together, CR 603.2c) and "When[ever] enchanted/equipped creature dies" (`Host`, an `Affected.AttachedHost`) are `TriggerDef.ObjectLeaves` (CR 603.6c, 603.10a, 700.4). It matches on the intact board, so `What` is asked of the permanent as it was, and a source leaving in the same move sees the others and its host. It has no "it": the card in the new zone is a new object (CR 400.7). `PermanentPhrase` reads the noun with `departure: true`, which admits only words it can answer for a departing permanent (types, subtypes, "permanent", "with toughness N or greater", tokens, +1/+1 counters). "Your graveyard" asks the owner and is not read. Its lines are proved by `WatchedEventPartition`.

`WatchedEventPartition` is the one product of event rows and instruction rows (`TriggerProduct`, one file a row in `CardText/Families/TriggeredRows`). An event row is the exact `TriggerDef` shape, what each of its shapes offers the instruction (`TriggerOffer`: the source, the source still a permanent, the object, a player, an amount) and the zone it works from; an instruction row is the exact `EffectDef` shape, what each effect needs, and the words no whole-effect reader gives it. "It" is the source only where the trigger's own `Referent` says so. A pair is allowed when the event offers all the instruction needs. The events today are your own cast (`SpellCast` for `You`, with a filter the spell answers by itself; the older cast readers keep the frames their records cite), a departure (`ObjectLeaves`) and an entry (`ObjectEnters`, including singular "When", except "wasn't put onto the battlefield with this ability"). A new row brings one side only: the file, and a `TriggerEventGame` or a `TriggerInstructionGame` in the Api tests, which `TriggerProductInAGameTests` plays against every row of the other side (the argument is in section 4.8a of the line-shape proof design). It claims every pool line that pairs with it at once, and `WatchedDeathInAGameTests` plays each from its words (most of them through `WatchedDeathInAGameTestsSecondPart`, in another CI job): words those games do not know are added to `TriggeredWords`. The `destroy-target` row is one permanent or "up to one", its filter the words' own, chosen as the ability goes on the stack (CR 603.3d, 608.2b); a phrase that names the event is not read. A targeted row of another instruction is the same file with another effect: `Takes` says which targets (`One` for one in a zone, a graveyard too), "another" and "blocking this creature" need the source without the row saying so, `Read` and `Render` hold words no family of the grammar reads, and `EffectDef.OptionalQuestion` is what its "you may" asks. The `joined` row runs its independent steps in printed order. Each targeted step keeps its own request. A row's `Joins` or `JoinedHosts` declares when its effect can be a step. A `TriggerOwnEventRow` (the marker counters, the creature-token Spider) is a partition played on its own event and paired with no event row; its citation is its own id. `TriggerProductClosedTableTests` counts the trigger partitions, which only fall. A card with a product line is played whole, at two and four seats, by `TriggeredLineProofTests`. The cards that become playable get their definition and record in the same pull request, each played whole. Nothing is claimed by default: an effect in no row is refused, and the older rule (`TriggeredLineFamily.ProvedBefore`) keeps only the pairs of `FrozenPairs`, which is closed and only falls (`TriggerProductClosedTableTests`). An entry line the older rule already had stays there, and an entry a more specific partition owns stays with that partition.

"When you cast this spell, copy it" is a stack-only entry in the watched trigger product. It watches
the source's own committed cast and uses the existing exact-cast operand and copy operation (CR 113.6k,
601.2i, 603.2, 707.10). The trigger retains the spell if it leaves the stack (CR 608.2h). Its controller
gets the copy with the spell's choices, including its current targets. A resolving permanent spell copy
enters as a token and bypasses token-creation effects (CR 608.3f, 111.13).

For a watched-only event the trigger code takes new files only. The `TriggerDef` record, which binds the event
and its players (CR 603.2, 603.3a), goes in `Definitions/Frames`. Its `WatchedTriggerEventRow<TTrigger>` and
public trigger node family share one file in `CardText/Families/TriggeredRows`. The row supplies offers, an
example of each printed shape and `SourceIn`, which writes the record with `DefinitionSourceWriter`. A head
that names its host gives `PrintedReference`, and `SourceReferenceParameter` if it is written with `writer.Self`.
Set `AllowsNonpermanentHost` for a head read on an instant or sorcery. The route table refuses an example the
grammar or another row claims. The tests take one new file each: `RecordCase<T>` in
`Definitions/Cases`, `FrameTriggersInAForkTests.[Record].cs` and the Api tests' `TriggerEventGame`.

A count of permanents controlled by a player named by the trigger (`QuantityDef.ControlledByNamedPlayer`) reuses the counted battlefield noun. The firing preserves the actual damage recipient, the declared defender when the attack names a player, or the player beginning the named step. The count is taken once when the instruction applies. If that player has left, the game's last-known store uses the battlefield view taken before they left, and before the moves of the state-based check in which they lost (CR 603.2, 608.2h, 704.3, 800.4i). Only a firing with such a count makes the store keep that view, and the next turn drops it. An instruction of another kind that needs it extends `TriggeredAbility.NamedPlayerCount`. `TriggerDef.EachUpkeep` and `EachCombat` stamp the player whose step it is as the triggering player, so any instruction can read it. The source counters row places the resulting batch on the original object through the ordinary counter replacement path (CR 122.6, 400.7).

A pair the game cannot play declares why in its `TriggerInstructionGame.Excludes` override, beside its example words in `Majik.Core.Api.Tests/Families/TriggeredRows/`. Put a reason that applies across instructions in the corresponding `TriggerEventGame` file. Cite the applicable rule and narrow the exclusion to the heads and words that need it. `OnlyWhatTheEventCannotGiveIsLeftOut` checks both directions against the parsed product and identifies the fixture file for each mismatch. For example, an instruction played only after the source's own attack declares `at is SelfAttackEventGame ? null : "CR 508.3a: ..."`, and one that changes its source returns `at.CannotChangeSource`. A new event says what it supplies, and the instructions already there read it: `NamesPlayer` ("that player"), `ItNamesSource` ("it"), `CannotChangeSource` (the source is no permanent to change), `CopyEntersAgain` (a new copy would be the next event) and `NoCombatDamageAmount` (null when one hit supplies its damage). `TriggerProductInAGameTests` itself is not edited. `TriggerOffer` uses flags in the matching path. Give a new flag an unused bit in `TriggerProduct.cs`. `TriggerOfferGuardTests` checks the values as part of `tools/full-check.sh`.

A type that creates a spell cast during resolution declares `[CastsWhileResolving]` on the type (CR 608.2g). `CastPermissionGuardTests` checks that each use of the resolving cast permission has a declaration and that each declaration has a use.

A controller's instant or sorcery cast can put a named counter on the source. A strict upper bound reads that kind of counter on the original source at the cast and again as the trigger resolves (CR 122.1, 603.4, 608.2h). If the source has left, the condition uses its last known count. Placement requires the same battlefield object (CR 400.7). Counter replacements can increase a permitted placement past the threshold (CR 614.1, 614.16).

An entry that names one object can supply it to an intervening condition. The namesake condition uses the entrant's current rule names or the names recorded for its last battlefield incarnation (CR 201.2a, 400.7, 603.4, 608.2h). Each check uses the firing controller's zones and compares current creatures on the battlefield and creature cards in the graveyard. Only the exact entering incarnation is left out of the battlefield comparison. A card in the graveyard or a permanent that returned after a blink is a new object and can share the old incarnation's name. The graveyard comparison excludes tokens that are still there before state-based actions (CR 108.2b, 111.7). A split card contributes both names, and a double-faced card in the graveyard has its front face's name (CR 709.4a, 712.6a).

The self-attack event offers the attack to the damage row for “the player or planeswalker it's attacking.”
The recipient is read as damage resolves, using the exact attacker's current assignment, including a reselection
(CR 508.7a, 608.2h). If that object left the battlefield, the combat record retains its last attack
(CR 400.7, 608.2h). Removal from combat while it is still on the battlefield clears the assignment
(CR 506.4); the official ruling of 2020-11-10 on Fathom Fleet Swordjack says the same of both cases. An
attacked planeswalker removed from combat, a departed player, and a battle that is not also a planeswalker
receive no damage from this instruction (CR 506.4c, 506.4e, 609.3, 800.4a).

`TriggeredAbilityDef.FunctionsIn` gives a typed trigger its active zone (CR 113.6m). A graveyard ability that offers mana to return its own card asks through `ResolutionPayment` as the ability resolves (CR 118.12, 605.3a). On payment it moves that exact source object from the payer's graveyard to hand through `ZoneService` (CR 109.5, 400.3, 400.7). The payment instruction still resolves after the source moves (CR 113.7a, 608.2c).

Frontier Siege uses the linked entry choice for its two branches (CR 607.2m, 614.12c). Khans triggers at the start of each of the controller's main phases, including additional mains (CR 505.1). Dragons captures each creature that enters with flying and announces its target as the trigger goes on the stack. Its controller chooses whether to fight at resolution. The fight uses both original battlefield objects and checks target legality after the choice (CR 400.7, 603.3d, 603.5, 608.2b, 701.14).

A hand-cast library reveal uses the spell mana value fixed when its face and X are announced. The cast event supplies that value after payment, and the firing retains it if the original spell leaves the stack. The controller publicly reveals that many cards from the top of their library, may cast one eligible spell during resolution using a permission restricted to that revealed library object, and puts the remaining original cards on the bottom in seeded random order (CR 202.3e, 601.2i, 608.2g, 701.20a).

A single-card library reveal can use a limit on the proposed spell or test the card in the library before offering any cast (CR 202.3, 601.3e, 608.2g). The resolving cast checks the original revealed object and uses the ordinary casting pipeline. An optional tapped land entry checks its library characteristics and goes through the zone-move pipeline (CR 305.4, 712.8a). A draw conditioned on the card still being on top checks the original incarnation and then uses the ordinary draw (CR 400.7, 608.2c).

An optional discard followed by “If you do, draw” offers one resolution payment to the firing's controller. Once that player pays by choosing and discarding a card, the typed draw runs in order (CR 118.12, 121.2, 603.5, 608.2c). The cost question belongs to the payment, and the hand choice stays private to the payer.

An optional sacrifice followed by “If you do” uses the resolving ability's controller and the shared permanent
picker (CR 109.5, 118.12, 608.2c, 701.21a). “Another” excludes the firing's source incarnation (CR 400.7).
The completed move records the permanent's last-known characteristics and the exact resulting object for the
paid instruction (CR 400.7j, 608.2h). A redirect to exile still counts as payment. Sacrifice triggers are collected
with the move and wait for the enclosing ability to finish (CR 603.2, 603.3).

An optional fixed tap paid during resolution uses the normal payment offer and permanent picker. The resolving ability's controller can tap eligible permanents they control, including creatures that entered this turn (CR 109.5, 118.3, 302.6, 603.3a). The payment receipt determines whether the follow-up instruction happens during that resolution (CR 118.12, 608.2c).

`EffectDef.OptionalBehold` offers the firing's controller a resolution payment through `Behold.MayAsync`. A qualifying permanent they control or a qualifying card they reveal from hand pays for the typed follow-up instruction (CR 118.12, 603.5, 701.4). Other seats see the chosen hand card for the reveal window.

Path of Discovery pairs `TriggerDef.ObjectEnters` with `EffectDef.ExploreTriggeringPermanent`. Each firing names one entrant's battlefield incarnation (CR 603.2c, 400.7). `ExploreAction` publishes the public library reveal before moving a land or putting a counter on the explorer. It uses the explorer's current controller or its last battlefield controller if it left (CR 701.44), and `CreatureExploredEvent.ExploredObject` names that exact incarnation.

A creature's self-entry monarch trigger gives its firing's controller the crown through the shared monarch action (CR 109.5, 603.3a, 726.3). Skyline Despot creates its Dragon at that controller's upkeep only if that player is the monarch when the trigger would fire and again when it resolves (CR 603.4).

Explicitly enqueueing a typed modal trigger while its earlier firing is unresolved gives the new firing its own identity and source stamp. APNAP groups it by its captured controller, and the chosen order carries the same firing objects onto the stack (CR 400.7, 603.3a–c). Replay identifies a modal order option by its stamped source, incarnation, controller and the firing's own creation slot. The occurrence counts offers with that same binding.

A mandatory choose-one typed trigger uses the existing mode prompt before the stack entry is published (CR 603.3c, 700.2b). The trigger offers modes whose independent target requirements can be met for that firing, using the saved triggering player when a selector names that player. `ModalTargetLayout` lays out the spell's or trigger's requirements in printed order, with empty slots for unchosen modes (CR 700.2c). Effects read the chosen mode's own slots. Resolution rechecks the held targets against the requirements of the announced mode (CR 400.7, 608.2b). A game fork carries the announced choice, proof trace and held target identities, and a firing that still waits makes its choices in the fork. Replay uses the recorded mode and target answers through the existing prompt contract.

A live trigger-count rule checks the cause and the permanent's controller when the ability matches (CR 603.2c–d, 611.3a). Each applicable rule adds one firing for its cause. Cast and copy rules read the spell on the stack. Entry rules read the entrant and the static abilities on the settled battlefield, including simultaneous entrants (CR 603.6a). Departure rules use the departing characteristics and the pre-move board for look-back triggers (CR 603.10a). For a one-or-more trigger, a rule contributes once across all members of the batch that match the trigger. A prohibition wins (CR 101.2). The match retains the count through announcement. Each firing gets its own order, modes, targets and stack entry, and the source's turn ledger limits the total. Delayed and reflexive triggers are outside this rule (CR 603.7, 603.12). So is an emblem's ability, whatever permanent made the emblem (CR 114.5): the permanent must have the ability itself.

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

The keyword-sharing instruction reads the first keyword and the continuation as one ordered list. Each upkeep and combat event includes every active player's step, including additional ones (CR 500.8–9, 503.1a, 507.2). The condition for each keyword is inside the instruction (CR 603.4, 608.2h). The firing's controller supplies the battlefield donors and the affected creatures as it resolves. A self grant affects the original permanent if it is still on the battlefield (CR 400.7). The resolved grants survive later changes to the source or donors until cleanup (CR 611.2c, 514.2).

`TriggerDef.AttacksSelf.While` qualifies the attack declaration. It checks who controls the attacker and the permanents as they exist at that declaration (CR 508.3a, 109.5). A firing that already qualified resolves with its saved controller and source object. A stun counter placed on that source follows the normal counter replacement and untap rules (CR 400.7, 122.1d, 122.6).

A resolution instruction about the power of a triggering spell reads its captured cast occurrence as it reaches that instruction (CR 608.2c, 608.2h). Each conditional checks the spell's current power on the stack or the power frozen when it left. Damage that uses the ability source's power reads the source then, including its exact battlefield snapshot after departure. The damage funnel handles one event for all live opponents in APNAP order (CR 101.4, 102.3, 120.4, 800.4a).

A triggered instruction can place a named marker on its source and then create one creature token per marker (CR 608.2c,
608.2h, 614.16). The placement and token creation each use their ordinary replacement path. The quantity reads the source
between those steps, using its last battlefield state if it has left. The batch goes to the resolving trigger's controller.

A typed optional draw trigger carries its question with the firing's program. The firing controller answers once on resolution (CR 603.5). A draw prohibition prevents the choice. An empty library still allows acceptance and may cause a loss at the next state-based action check. An accepted draw goes through the usual draw replacement path (CR 121.3–4, 608.2d, 614.11).

A spell or ability can resolve `EffectDef.RepeatThisTurn` to register a delayed frame for the rest of the turn (CR 603.7b–e). It records the resolving controller, source incarnation, and announced X. Each later matching event supplies its own operands and queues an independent firing. Countering or copying that firing leaves the registration active. A fork rebuilds the registration and its firings with the fork's seats and objects. The controller's departure or cleanup removes the registration. Firings already waiting when cleanup ends the duration can still go on the stack during cleanup (CR 514.2–3a, 800.4a).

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
ability has been used), and a firing withdrawn by a reversed action gives it back (CR 603.2, 734.1). "For the first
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

If more than one of those entrants is a legal bearer, the resolving ability's controller
chooses one without targeting (Rules 301.5c, 608.2c–d, and 701.3). An illegal attachment leaves the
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

A resolved effect can also end several changes with its source: `EffectDef.GainControl` with a `Duration`, `EffectDef.LoseAllAbilities` and `EffectDef.RestrictCombat` with a `Duration` (attack, block or both) each bind the exact source and target as they resolve. Each restriction is one effect (`RuleEffects.CantWhile`), every part of one checkpoint ends together, and none begins when the source has already left (CR 611.2b, 400.7). The older `RuleEffects.Cant(..., untilEndOfTurn: false)` tracks no object and is not a conditional restriction. Where the text gives all of them as one instruction, `EffectDef.Together` (not a `Sequence`) starts them together: each asks on one board whether it can begin and no ability is judged between them (CR 611.2b, 603.10). The partition `enters-take-and-stop` reads that sentence for a Human or artifact an opponent controls, with the target judged once, before the first change (CR 608.2b).

Each row of the turn's damage (`TurnState.DamageDealt`) records the controller of the source as the damage was dealt (`SourceController`, CR 109.5, 608.2h). `QuantityDef.DamageDealtToSourceByThatPlayer` sums the rows dealt to the object that was the ability's source (CR 400.7) for one player, and `EffectDef.PlayersDraw` fixes each drawer's number before anyone draws (CR 121.2c). `LeavesDamageDrawPartition` reads the leaves-the-battlefield line that uses them (CR 603.10a).

An instruction that draws, mills, or carries out another instruction overrides `EffectDef.CardsTakenFromLibrary` beside its `Resolve` (guard: `LibraryTakeGuardTests`). The bot reads it through `DrawRule`, which keeps one card for its next draw step unless the action wins, and takes a draw that finishes an opponent (CR 121.4, 704.5b).

Reveal-trigger instructions that count nonlands keep their counter placement and
draw inside the same reveal batch. The sequence preserves the printed order,
and counters affect only the source permanent that generated the ability
(CR 400.7, 608.2c, 608.2h, 701.20).

For casts with fewer than 20 cards in the bot's library, `DrawRule` also checks typed mandatory upkeep draws through its next draw step (CR 503.1, 504.1). It reads the abilities of the proposed permanent and visible permanents at every seat, so an opponent's group draw can already have committed one of the bot's cards. It uses public library sizes and the current battlefield to project draw steps and upkeep triggers in order. Optional draws are decisions at resolution. A draw that wins first or a working empty-library replacement can make the cast worthwhile. The forecast also counts the life that typed "whenever ... draws a card" triggers take for each of those draws (CR 121.2, 704.5a): `LibraryTakeProbe.TriggeringPlayer` supposes their firing. A cast is held only when it is what loses the game: a bot that is lost at its next draw step anyway keeps looking for an answer.

### Token bodies and delayed exile

A creation instruction that gives a token an X/X body reads its typed quantity once per batch (CR 111.3, 608.2h).
A copy keeps that determined body (CR 707.2). A 0/0 still enters and then dies at the state-based action check (CR 704.5f).
A next-end-step exile holds the committed battlefield identities from the batch and fires once at the next beginning of an end
step (CR 400.7, 513.1, 603.7). Copies of the trigger keep those identities. Copies of the tokens do not acquire the delayed exile.
Both bots make such tokens only when they can still fight (`BriefTokenPolicy`, asked through `TurnChangePolicy`).

## Fights with two targets

A fight with two required targets announces both when it goes on the stack (CR 603.3d). An instruction that says the
controller may have those creatures fight asks at resolution, once both can still fight (CR 608.2b, 608.2d, 701.14b).
`EffectDef.Fight.FightersAsync` returns the original object references that committed to the simultaneous fight, before
state-based actions. Zero power and damage prevention still leave fighters in the result (CR 701.14, 704.3).
