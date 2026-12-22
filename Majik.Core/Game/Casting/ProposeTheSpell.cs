using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

using Majik.Core.Game.Proposals;
using Majik.Core.StateMachine;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.2a — "To propose the casting of a spell, a player first moves that
/// card from where it is to the stack." Whether the player may begin to cast it
/// (CR 601.3) is asked first, before anything moves.
/// <para>A card cast from the hand moves now. A library cast also leaves its
/// origin list now, so payment can use the current library. Other non-hand
/// casts keep their source placement until CR 601.2i, including the graveyard
/// escape counts for "other cards".</para>
/// </summary>
internal sealed class ProposeTheSpell : ICastStage
{
    public string Rule => "601.2a";

    public Task<CastProposal> RunAsync(CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        var (card, caster) = (proposal.Card, proposal.Caster);
        if (WhyCantBegin(proposal, context.Game, context.Stack.IsEmpty, out var libraryHaste) is { } cannot)
        {
            throw new InvalidOperationException(cannot);
        }

        var from = card.Zone;
        var triggers = caster.Game?.Services.Triggers;
        var commanderEffects = caster.Game is { } game && game.Commanders.IsCommander(card)
            ? game.Services.Effects : null;
        IReadOnlyList<ITriggeredAbility> fired = Array.Empty<ITriggeredAbility>();
        var leftLibrary = false;
        context.Journal.Record(() =>
        {
            if (leftLibrary) ZoneService.RestoreLibraryCast(card);
            context.Stack.EndCast(card);
            var before = triggers?.PendingCount ?? 0;
            if (card.Zone == ZoneType.Stack) context.Zones.PutBackReversed(card, ZoneType.Stack, from, controller: caster);
            context.Checkpoint.Reverse();
            if (commanderEffects is not null && card is Card commander)
            {
                commander.SetCastFace(null);
                commanderEffects.BumpGeneration();
            }
            // CR 732.1 — "No abilities trigger ... as a result of an undone action."
            triggers?.Withdraw(triggers.QueuedSince(before));
            triggers?.Withdraw(fired);
        });

        // CR 702.37c, 708.3. Record the rollback first, then conceal the
        // permanent before a stack entry or zone move can be observed.
        if (proposal.Alternative is FaceDownCastCost && card is Permanent permanent)
        {
            permanent.SetCastFace(SpellFace.FaceDown);
            permanent.MarkFaceDown();
        }
        context.Stack.BeginCast(card, caster, context.NextId(), proposal.Alternative);
        bool? libraryPermissionGrantsPrice = null;
        if (from == ZoneType.Hand)
        {
            var queued = triggers?.PendingCount ?? 0;
            context.Zones.MoveCard(card, from, ZoneType.Stack, controller: caster);
            fired = triggers?.QueuedSince(queued) ?? fired;
        }
        else if (from == ZoneType.Library)
        {
            // CR 601.2b. The permission that gave this spell its price was checked while it was on top.
            libraryPermissionGrantsPrice = GrantedLibraryPrice(proposal, context.Game);
            context.Zones.LiftLibraryCast(card);
            leftLibrary = true;
        }
        // Hand casts invalidate through their zone move. Other commanders can
        // change characteristics as proposed spells without a committed move.
        if (from != ZoneType.Hand) commanderEffects?.BumpGeneration();
        return Task.FromResult(proposal with
        {
            From = from, LibraryPermissionGrantsPrice = libraryPermissionGrantsPrice, LibraryHasteGranted = libraryHaste,
        });
    }

    public DryStep<CastProposal> DryRun(CastProposal proposal, CastDryContext context)
    {
        if (WhyCantBegin(proposal, context.Game, context.Game.Stack.IsEmpty, out _) is { } why) return new(proposal, why);
        var from = proposal.Card.Zone;
        return proposal with
        {
            From = from,
            LibraryPermissionGrantsPrice = from == ZoneType.Library ? GrantedLibraryPrice(proposal, context.Game) : null,
        };
    }

    private static bool GrantedLibraryPrice(CastProposal proposal, GameContext game) =>
        proposal.Alternative is { } price && CastCosts.IsPermissionPrice(price, proposal, game);

    // CR 715.3b — a card cast as its inset has the inset's types, not the card's.
    private static bool IsLandAsCast(ICard card, IAlternativeCost? alternativeCost)
    {
        using var asCast = alternativeCost is AdventureAlternativeCost && card is Card concrete
            ? concrete.ReadAsFace(CastFaces.For(card, alternativeCost)) : null;
        return CurrentTypes.HasType(card, CardType.Land);
    }

    /// <summary>
    /// CR 601.3 / 117.1 / 118.9 — why the player may not begin to cast it this
    /// way, or null: timing, the zone it is cast from, the alternative cost's
    /// own conditions and "can't cast" effects. Asked before anything moves,
    /// so <see cref="Cards.ICard.Zone"/> is where it is cast from.
    /// </summary>
    private static string? WhyCantBegin(CastProposal proposal, GameContext ctx, bool stackIsEmpty, out bool libraryHaste)
    {
        libraryHaste = false;
        var (card, caster, alternativeCost) = (proposal.Card, proposal.Caster, proposal.Alternative);
        if (alternativeCost is FaceDownCastCost faceDown && !faceDown.CanCastFor(card, caster))
            return "This card has no face-down cast of that kind (CR 702.37).";

        using var hiddenFace = alternativeCost is FaceDownCastCost && card is Card concrete
            ? concrete.ReadAsFace(SpellFace.FaceDown) : null;
        // CR 305.9 — a land is played, never cast, whatever else it is and
        // whatever cost a permission names; casting one would pass by the land
        // play (#4867).
        if (IsLandAsCast(card, alternativeCost))
        {
            return $"Cannot cast {card.Name}: a land is played, not cast (CR 305.9).";
        }

        // CR 118.6 — an object with no mana cost can't be cast for it, whether
        // nothing else was chosen or a permission charges it.
        if ((proposal.WithPriority || proposal.WhileResolving) && UnpayableCost.Applies(card, alternativeCost))
        {
            return $"Cannot cast {card.Name}: it has no mana cost (CR 118.6).";
        }

        if (WhyNotAtThisTime(proposal, ctx, stackIsEmpty) is { } timing) return timing;

        // CR 601.3 — whether anything lets this player cast it from where it
        // is. An alternative cost grants no zone of its own.
        if (CastFrom.WhyNot(proposal, ctx, out libraryHaste) is { } from) return from;

        // Alternative cost legality check (CR 118.9 — zone restriction etc.).
        // An effect casts the card from where it found it (CR 608.2g).
        if (alternativeCost is not (null or FaceDownCastCost) && !(proposal.WhileResolving
                ? alternativeCost.ConditionsHold(card, caster)
                : alternativeCost.CanCastFor(card, caster)))
        {
            return $"Cannot use alternative cost {alternativeCost.Description} for {card.Name}";
        }

        // CR 118.9 — "If it's not your turn …" (the Force cycle).
        if (alternativeCost is PitchAlternativeCost pitch && !pitch.IsLegalInContext(ctx.ActivePlayer))
        {
            return $"Cannot cast {card.Name} via pitch: it is the caster's own turn (CR 118.9 timing gate).";
        }

        // CR 118.9 — a printed alternative cost's own turn condition.
        if (alternativeCost is PrintedAlternativeCost printed && !printed.IsLegalOnTurnOf(ctx.ActivePlayer, caster))
        {
            return $"Cannot cast {card.Name}: {printed.Description} is not allowed on this turn (CR 118.9).";
        }

        // CR 702.115a — surge: another spell was cast this turn.
        if (alternativeCost is SurgeAlternativeCost surge && !surge.IsLegalInContext(caster))
        {
            return $"Cannot cast {card.Name} via surge: caster has not cast another spell this turn (CR 702.115a).";
        }

        // CR 117.1 / 715.3b / 709.3 — a sorcery adventure or split half.
        if (!proposal.WhileResolving && alternativeCost is IFaceCastCost face
            && !face.IsLegalInContext(ctx.ActivePlayer, ctx.CurrentPhase, stackIsEmpty, caster))
        {
            return alternativeCost is AdventureAlternativeCost adventure
                ? $"Cannot cast {card.Name} as {adventure.Kind}: sorcery-speed restriction (CR 117.1 / 715.3b)."
                : $"Cannot cast {face.FaceName}: a sorcery is cast only in its caster's main phase with an empty stack (CR 117.1 / 307.1).";
        }

        // CR 601.2a / 117.6 / 113.6 — the zone it is cast from (Hogaak,
        // Drannith Magistrate, Grafdigger's Cage).
        if (Majik.Core.Rules.ActionValidator.WhyCantCastFrom(card, caster, card.Zone) is { } zone)
        {
            return $"Cannot cast {card.Name}: {zone}";
        }

        // CR 601.3 — "can't cast" effects (a named spell, Void Winnower, ...)
        // bind every way of casting. The card reads as the spell being cast
        // (CR 601.3e). X is not announced yet: one that could allow the spell
        // lets it begin (CR 601.3a); it is judged again once announced.
        return Majik.Core.Rules.ActionValidator.WhyCantBeginToCast(card, caster, alternative: alternativeCost);
    }

    /// <summary>
    /// CR 117.1a / 302.1 / 307.1 — whether this is a time the spell may be
    /// cast. A cast with priority keeps its card's timing however it is paid
    /// for; one an effect makes while resolving does not (CR 608.2g). Either
    /// way a card's own "cast only ..." clause holds (CR 601.3). A context with
    /// no step judges no timing.
    /// </summary>
    private static string? WhyNotAtThisTime(CastProposal proposal, GameContext ctx, bool stackIsEmpty)
    {
        var (card, caster) = (proposal.Card, proposal.Caster);
        if (ctx.CurrentPhase is not { } step) return null;

        if (proposal.WithPriority)
        {
            var sorcerySpeed = step.IsMain() && ReferenceEquals(ctx.ActivePlayer, caster) && stackIsEmpty;
            if (Majik.Core.Rules.ActionValidator.WhyCantCastNow(card, caster, sorcerySpeed, step) is { } now)
            {
                return $"Cannot cast {card.Name}: {now}";
            }
        }
        else if (proposal.Alternative is null && !proposal.WhileResolving
            && !CastingPermission.CanCast(card, caster, ctx.ActivePlayer, step, stackIsEmpty, out var reason))
        {
            return $"Cannot cast {card.Name}: {reason}";
        }
        // A cast an effect makes while it resolves (cascade, suspend) is never
        // at a time a sorcery could be cast, so "only any time they could cast
        // a sorcery" stops it (Teferi, Time Raveler).
        else if ((proposal.Alternative is not null || proposal.WhileResolving) && Majik.Core.Rules.CastingRestrictions.MustCastAtSorcerySpeed(caster))
        {
            return $"Cannot cast {card.Name}: {caster.Name} can cast spells only any time they could cast a sorcery (CR 601.3).";
        }

        return card is Card { CastTimingRestriction: { } timingAllows } && !timingAllows(step)
            ? $"Cannot cast {card.Name}: its cast-timing restriction does not allow casting during the {step} step (CR 601.3)."
            : null;
    }
}
