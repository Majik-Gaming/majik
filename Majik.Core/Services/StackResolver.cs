using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.Zones;

namespace Majik.Core.Services;

/// <summary>
/// Handles resolution of stack objects.
/// Implements Magic: The Gathering stack resolution rules (Rule 405, 608).
/// </summary>
public class StackResolver
{
    private readonly IEventBus? _eventBus;
    private readonly ZoneService? _zoneService;
    private readonly StateBasedActions? _stateBasedActions;

    public StackResolver(IEventBus? eventBus = null, ZoneService? zoneService = null, StateBasedActions? stateBasedActions = null)
    {
        _eventBus = eventBus;
        _zoneService = zoneService;
        _stateBasedActions = stateBasedActions;
    }

    /// <summary>
    /// PLAN 01 — resolve the top object on the stack on the async path
    /// (CR 608). The CR 603.4 intervening-if recheck and the CR 608.2b
    /// target-legality recheck stay SYNCHRONOUS and run before the await, so
    /// resolution ordering is unchanged. The resolving object's effects are
    /// awaited via <see cref="IStackObject.ResolveAsync"/>, threading the
    /// agent for the object's controller (resolved via
    /// <paramref name="agentLookup"/>) plus the live <paramref name="game"/>.
    /// </summary>
    /// <param name="agentLookup">
    /// Maps a controller to its agent for the resolution context. Null (the
    /// default) leaves the agent unbound — effects on the legacy sync path
    /// don't read it. The async driver supplies <c>AgentRegistry.Get</c>.
    /// </param>
    /// <param name="game">Live game context for async effects; may be null.</param>
    public async Task<IStackObject?> ResolveTopAsync(
        Majik.Core.Stack.Stack stack,
        Func<Player, IPlayerAgent?>? agentLookup = null,
        GameContext? game = null,
        CancellationToken ct = default)
    {
        if (stack == null)
        {
            throw new ArgumentNullException(nameof(stack));
        }

        if (stack.IsEmpty)
        {
            return null;
        }
        stack.ZoneService ??= _zoneService;

        // Pop the object from stack and resolve it
        var topEntryId = stack.TopEntryId;
        var below = stack.Count - 1;
        var top = stack.Pop();
        if (top != null)
        {
            // Rule 603.4: re-check intervening-if for triggered abilities. If false,
            // the ability is removed from the stack and its effects do not occur.
            // SYNCHRONOUS — runs before the resolution await (CR 603.4 / 608.2b).
            if (top is ITriggeredAbility triggered && !triggered.CanBePutOnStack())
            {
                _eventBus?.Publish(new TriggeredAbilityCounteredEvent(
                    triggered, TriggeredAbilityCounteredEvent.InterveningIfFailed)
                {
                    EntryId = topEntryId,
                });
                return top;
            }

            // CR 608.2b — spell with at least one chosen target: if every
            // target is now illegal, the spell is countered on resolution.
            // #4601 — always: every target is judged by its requirement's
            // TargetSpec (Spell.IsTargetLegal), with no opt-in.
            // SYNCHRONOUS — runs before the resolution await.
            if (top is Majik.Core.Spells.Spell spellRecheck && spellRecheck.ChosenTargets.Count > 0)
            {
                var anyLegal = Enumerable.Range(0, spellRecheck.ChosenTargets.Count)
                    .Any(i => spellRecheck.IsTargetLegal(i, game));
                if (!anyLegal)
                {
                    PutCounteredSpellInGraveyard(spellRecheck, stack);
                    _eventBus?.Publish(new StateBasedActionExecutedEvent(
                        $"{spellRecheck.Card.Name} countered: all targets illegal"));
                    // CR 608.2b — countered by the rules, not by a spell or
                    // ability: no countering controller or object.
                    _eventBus?.Publish(new SpellCounteredEvent(spellRecheck, counteringController: null)
                    {
                        Reason = SpellCounterReason.AllTargetsIllegal,
                    });
                    return top;
                }
            }

            // Resolve the object (Rule 608.1) on the async path. Mark this
            // object's controller as the "currently resolving" controller for
            // the duration so a counter effect run during resolution (a
            // counterspell's own resolution) attributes the counter to its
            // controller — "a spell or ability you control counters a spell"
            // (Baral, Chief of Compliance). Restored afterward so nested /
            // sequential resolutions don't leak the attribution.
            var agent = agentLookup?.Invoke(top.Controller);
            var previousResolutionController = stack.CurrentResolutionController;
            var previousResolving = stack.CurrentlyResolving;
            var previousResolvingEntryId = stack.CurrentlyResolvingEntryId;
            var previousResolvingIndex = stack.CurrentlyResolvingIndex;
            var previousExiled = stack.ResolvingExiled;
            stack.ResolvingExiled = false;
            var exiled = false;
            stack.CurrentResolutionController = top.Controller;
            stack.CurrentlyResolving = top;
            stack.CurrentlyResolvingEntryId = topEntryId;
            stack.CurrentlyResolvingIndex = below;
            // #3991 — CR 609.7: damage dealt while this object resolves has
            // its source; the previous source comes back afterwards.
            var damageSource = Majik.Core.Effects.DamageSourceScope.Enter(top);
            try
            {
                await top.ResolveAsync(agent, game, ct).ConfigureAwait(false);
            }
            finally
            {
                damageSource.Dispose();
                // CR 725.1b — it ended the turn or combat and was exiled: it has no last step.
                exiled = stack.ResolvingExiled;
                stack.ResolvingExiled = previousExiled;
                stack.CurrentResolutionController = previousResolutionController;
                stack.CurrentlyResolving = previousResolving;
                stack.CurrentlyResolvingEntryId = previousResolvingEntryId;
                stack.CurrentlyResolvingIndex = previousResolvingIndex;
            }

            // CR 608.2: the spell can still be on the stack during an entry replacement question.
            if (top is ISpell spell && !exiled)
            {
                var previous = stack.FinishingSpell;
                stack.FinishingSpell = spell;
                try
                {
                    var spellAgent = agentLookup?.Invoke(spell.Controller);
                    var spellCtx = ResolutionContext.For(spell.Controller, spellAgent, game, chosenTargets: null, ct);
                    await HandleSpellResolutionAsync(spell, spellCtx).ConfigureAwait(false);
                }
                finally
                {
                    stack.FinishingSpell = previous;
                }
            }
            else if (top is IActivatedAbility ability)
            {
                HandleAbilityResolution(ability);
            }
            else if (top is ITriggeredAbility triggeredAbility)
            {
                HandleTriggeredAbilityResolution(triggeredAbility);
            }

            // Fire resolution event
            if (top.Controller.Game is { } liveGame)
                await liveGame.Services.Triggers.DrainReturnsAsync(ct: ct).ConfigureAwait(false);
            _eventBus?.Publish(new StackObjectResolvedEvent(top) { EntryId = topEntryId });

            // Check state-based actions after resolution (Rule 704.1)
            // Note: In a full implementation, we'd need access to all players and cards
            // For now, this is a placeholder - SBA checking will be done at higher levels
        }

        return top;
    }

    /// <summary>
    /// CR 608.2b / 701.6a — a countered spell goes to its owner's graveyard; a
    /// copy just ceases to exist (CR 707.10c). Through ZoneService when there
    /// is one, so the card leaves the stack zone's list and CardMovedEvent fires.
    /// </summary>
    private void PutCounteredSpellInGraveyard(Majik.Core.Spells.Spell spell, Majik.Core.Stack.Stack stack)
    {
        // CR 608.2b — to the graveyard, by the spell's own exit rules
        // (flashback exiles, a copy ceases to exist: SpellStackExit).
        var to = Majik.Core.Spells.SpellStackExit.Destination(
            spell, Majik.Core.Spells.StackExitKind.Fizzled, ZoneType.Graveyard);
        if (to is not { } zone) return;
        var card = spell.Card;
        // CR 800.4a — the card left the game with its owner.
        if (card is Card { HasLeftTheGame: true }) return;
        if (_zoneService != null && card.Owner != null && card.Zone == ZoneType.Stack)
            _zoneService.MoveCard(card, ZoneType.Stack, zone, card.Owner);
        else
            Majik.Core.Spells.SpellStackExit.Leave(stack, spell, Majik.Core.Spells.StackExitKind.Fizzled, ZoneType.Graveyard);
    }

    /// <summary>
    /// PLAN 08 — handle spell resolution on the async path (Rule 608.2). Moves
    /// the resolved permanent to the battlefield via
    /// <see cref="ZoneService.MoveCardToAsync"/> so prompting ETB replacements
    /// (shock land "pay 2 life", Mox Diamond "discard a land") <c>await</c> the
    /// controller's agent off <paramref name="ctx"/> instead of blocking a
    /// thread-pool thread.
    /// </summary>
    private async ValueTask HandleSpellResolutionAsync(ISpell spell, ResolutionContext ctx)
    {
        if (spell == null)
        {
            return;
        }

        // CR 707.10c / CR 704.5e — a COPY of a spell ceases to exist as a
        // state-based action once it finishes resolving; it is never moved to
        // a zone. Its Card is the snapshot shared with the original (still on
        // the stack or already in another zone), so moving it here would drag
        // the ORIGINAL card somewhere it shouldn't go. The copy already ran its
        // effects above; just let it leave the stack (it was Pop()'d before
        // resolution) and disappear.
        if (spell is Majik.Core.Spells.Spell { IsCopy: true } copy)
        {
            if (copy.PermanentCopy is { } permanent)
                await Tokens.TokenFactory.ResolvePermanentCopyAsync(permanent, copy, _zoneService, ctx).ConfigureAwait(false);
            return;
        }

        var card = spell.Card;
        // CR 800.4a — the spell's owner left the game while it was resolving
        // and the card left with them: it goes nowhere.
        if (card is Card { HasLeftTheGame: true }) return;
        // CR 608.2n — the printed-type default (or an alt-cost override), then
        // the spell's own exit rules: flashback exiles, buyback returns it to
        // hand, rebound exiles a spell cast from hand (SpellStackExit).
        var intended = GetSpellDestinationZone(spell);
        if (intended == ZoneType.Graveyard && spell is Spells.Spell resolving
            && card is Card { Owner: not null } && _zoneService is { Replacements: not null } zones
            && (resolving.ReturnToHandOnResolution
                || !resolving.ExileWhenLeavesStack && SpellStackExit.CanRebound(resolving)))
        {
            if (card.Zone == ZoneType.Stack)
                await zones.MoveSpellWithReplacementsAsync(resolving, ctx).ConfigureAwait(false);
            return;
        }
        if (SpellStackExit.Destination(spell, StackExitKind.Resolved, intended) is not { } destinationZone)
        {
            return;
        }
        // A resolution cleanup effect may already have put the card there.
        if (card.Zone == destinationZone && destinationZone != ZoneType.Battlefield)
        {
            return;
        }

        // CR 701.24 — "shuffle this card into its owner's library" is read off
        // the spell, which the move ends (CR 400.7).
        var shuffleIn = card is Card { ShuffleIntoLibraryOnResolution: true };
        if (shuffleIn) ((Card)card).ClearShuffleIntoLibraryOnResolution();

        // Move card from stack to destination zone through ZoneService so
        // the destination zone's collection is updated AND CardMovedEvent
        // fires (downstream listeners — combat, triggers, log — rely on
        // these events). Direct card.Zone mutation skipped owner-zone
        // bookkeeping and silently created limbo permanents.
        if (_zoneService != null && card.Owner != null)
        {
            // Rule 608.3c. Only resolving as an Aura spell specifies its target.
            // A different effect moving a card from the stack follows Rule 303.4f/i.
            var attachment = destinationZone == ZoneType.Battlefield && card is Permanent aura
                && CurrentCharacteristics.HasSubtype(aura, Cards.Types.CardSubtype.Aura)
                ? AuraEntry.AttachedTo((spell as Spells.Spell)?.ChosenTargets.FirstOrDefault())
                : null;
            if (destinationZone == ZoneType.Battlefield && spell is Spells.Spell sneaked
                && sneaked.Program?.Alternative.TurnKeyword == Costs.AlternativePriceKeyword.Sneak)
                await Combat.EntersAttacking.PutAsync(ctx, _zoneService, sneaked, attachment).ConfigureAwait(false);
            else
                await _zoneService.MoveResolvedSpellAsync(spell, destinationZone, ctx, attachment).ConfigureAwait(false);
        }
        else
        {
            card.SetZone(destinationZone);
            if (destinationZone == ZoneType.Battlefield)
            {
                card.SetController(spell.Controller);
            }
        }

        // CR 701.24 — the spell shuffled into its owner's library: then shuffle it.
        // CR 701.24c: the library is shuffled even where a replacement sent the card elsewhere.
        if (shuffleIn && destinationZone != ZoneType.Battlefield && card.Owner is { } owner)
        {
            Majik.Core.Zones.LibraryShuffle.ShuffleLibrary(owner, "shuffled into its owner's library on resolution");
        }
    }

    /// <summary>
    /// Get the zone the spell should move to after resolution.
    /// Permanents go to battlefield, instants/sorceries go to graveyard (Rule 608.2).
    /// An alt-cost may override this via <see cref="Spell.PostResolutionZoneOverride"/>
    /// (CR 716.3d — Adventure spells exile instead of going to graveyard /
    /// battlefield; the override is stamped by <see cref="Game.SpellCastFlow"/>
    /// from <see cref="Costs.IAlternativeCost.PostResolutionZone"/>).
    /// </summary>
    private ZoneType GetSpellDestinationZone(ISpell spell)
    {
        // CR 716.3d / Flashback / similar — alt-cost-supplied destination
        // override wins over the printed-type default. We consult Spell
        // directly here (rather than re-threading the alt-cost through
        // StackResolver) because Spell is the only object on the stack
        // and SpellCastFlow already stamps the field at cast time.
        if (spell is Majik.Core.Spells.Spell concrete && concrete.PostResolutionZoneOverride.HasValue)
        {
            return concrete.PostResolutionZoneOverride.Value;
        }

        var card = spell.Card;

        // CR 608.3 override — a spell whose resolution returned ITSELF to its
        // owner's hand (Recross the Paths clash-win). Consume the per-cast
        // sentinel so a later cast / recast from hand starts clean.
        // CR 608.2n — "Shuffle this card into its owner's library".
        if (card is Card shuffled && shuffled.ShuffleIntoLibraryOnResolution)
        {
            return ZoneType.Library;
        }

        // CR 608.2m — "Exile this spell" as the last instruction (the Wishes).
        if (card is Card exiling && exiling.ExileOnResolution)
        {
            exiling.ClearExileOnResolution();
            return ZoneType.Exile;
        }

        if (card is Card concreteCard && concreteCard.ReturnToHandOnResolution)
        {
            concreteCard.ClearReturnToHandOnResolution();
            return ZoneType.Hand;
        }

        // Permanents go to battlefield
        if (CurrentCharacteristics.HasType(card, Cards.Types.CardType.Creature) ||
            CurrentCharacteristics.HasType(card, Cards.Types.CardType.Land) ||
            CurrentCharacteristics.HasType(card, Cards.Types.CardType.Enchantment) ||
            CurrentCharacteristics.HasType(card, Cards.Types.CardType.Artifact) ||
            CurrentCharacteristics.HasType(card, Cards.Types.CardType.Planeswalker) ||
            CurrentCharacteristics.HasType(card, Cards.Types.CardType.Battle))
        {
            return ZoneType.Battlefield;
        }

        // Instants and sorceries go to graveyard
        if (CurrentCharacteristics.HasType(card, Cards.Types.CardType.Instant) || CurrentCharacteristics.HasType(card, Cards.Types.CardType.Sorcery))
        {
            return ZoneType.Graveyard;
        }

        // Default to graveyard
        return ZoneType.Graveyard;
    }

    /// <summary>
    /// Handle ability resolution - execute ability effects (Rule 608.2).
    /// </summary>
    private void HandleAbilityResolution(IActivatedAbility ability)
    {
        if (ability == null)
        {
            return;
        }

        // Ability effects are executed during Resolve()
        // Additional handling can be added here if needed
    }

    /// <summary>
    /// Handle triggered ability resolution - execute ability effects (Rule 608.2).
    /// </summary>
    private void HandleTriggeredAbilityResolution(ITriggeredAbility ability)
    {
        if (ability == null)
        {
            return;
        }

        // Triggered ability effects are executed during Resolve()
        // Additional handling can be added here if needed
    }

    /// <summary>
    /// Check if the stack can be resolved (has objects).
    /// </summary>
    public bool CanResolve(Majik.Core.Stack.Stack stack)
    {
        if (stack == null)
        {
            return false;
        }

        return !stack.IsEmpty;
    }

    /// <summary>
    /// PLAN 01 — resolve every object on the stack on the async path, one at
    /// a time in LIFO order (CR 608.1). Threads the agent lookup + live game
    /// through each <see cref="ResolveTopAsync"/> call.
    /// </summary>
    public async Task ResolveAllAsync(
        Majik.Core.Stack.Stack stack,
        Func<Player, IPlayerAgent?>? agentLookup = null,
        GameContext? game = null,
        CancellationToken ct = default)
    {
        if (stack == null)
        {
            throw new ArgumentNullException(nameof(stack));
        }

        while (!stack.IsEmpty)
        {
            await ResolveTopAsync(stack, agentLookup, game, ct).ConfigureAwait(false);
        }
    }
}
