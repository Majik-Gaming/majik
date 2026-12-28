using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Choose whether the benefit of a reveal is worth sharing the top card (CR 401.2, 701.20).</summary>
public static class OptionalTopRevealPolicy
{
    internal sealed record Offer(string Question, EffectDef.RevealTopIf Reveal)
        : DecisionContext(DecisionReason.May, Question);

    internal sealed record LookOffer(DecisionReason Action, ObjectFilter Filter) : DecisionContext(Action);

    internal static Separation Arrange(Separate look, LookOffer offer)
    {
        var scope = new LiveScope(null, look.For, null);
        // The cards in this seat's question are the only candidates. Preserve their order within each group.
        var keep = new List<ICard>();
        var rest = new List<ICard>();
        foreach (var card in look.Cards)
        {
            if (card is Card candidate && LiveDefinition.Matches(offer.Filter, scope, candidate)) keep.Add(card);
            else rest.Add(card);
        }
        return new Separation(keep, rest);
    }

    /// <summary>Whether the activation spends mana and a tap at a useful time.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility
            {
                Definition: ActivatedAbilityDef
                {
                    Effect: EffectDef.RevealTopIf
                    {
                        Before: { Operation: LibraryOperation.Surveil },
                        Otherwise: EffectDef.PutCounters { Who: Affected.ThisObject },
                    },
                },
                Source: Permanent source,
            }) return true;

        if (game.CurrentPhase == StepStateType.End)
            return game.ActivePlayer is { } active && active != game.Self
                && game.Self.Game is not { Services.ExtraTurns.Pending: > 0 }
                && Game.Game.NextInTurnOrder(game.AllPlayers, active) == game.Self;
        if (game.ActivePlayer != game.Self || game.CurrentPhase?.IsMain() != true) return false;

        // Keep the source for combat when it can attack through the opposing board. Vigilance then leaves it available.
        return game.CurrentPhase == StepStateType.PostCombatMain || !source.IsEffectivelyCreature()
            || !BlockLegality.CanAttack(source, out _)
            || ContextOpponents.Of(game.AllPlayers, game.Self).All(p =>
                p.Zones.Battlefield.CardsView.OfType<Permanent>().Any(blocker => blocker.IsPresentOnBattlefield
                    && blocker.IsEffectivelyCreature() && !blocker.IsTapped
                    && blocker.GetEffectiveToughness() >= source.GetEffectivePower()
                    && blocker.GetEffectivePower() >= source.GetEffectiveToughness()));
    }

    internal static bool Accepts(Player player, Offer offer)
    {
        var library = player.Zones.Library.CardsView;
        if (library.Count == 0 || library[0] is not Card top) return false;
        if (SeatCardView.Of(player, top).MayKnowFace
            && !offer.Reveal.Matches(top, new LiveScope(offer.Source as Permanent, player, null)))
            return false;

        if (offer.Reveal.Then is EffectDef.DrawThen { Otherwise: EffectDef.PutCounters { Who: Affected.ThisObject } }
            && offer.Source is Permanent { IsPresentOnBattlefield: true } source && source.IsEffectivelyCreature()
            && offer.View?.Combat?.IsAttackingOrBlocking(source) == true)
            return false;
        return true;
    }
}
