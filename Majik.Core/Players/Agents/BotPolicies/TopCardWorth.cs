using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Definitions;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents.BotPolicies;

internal static class TopCardWorth
{
    internal sealed record RestOffer(string Question) : Decisions.DecisionContext(Decisions.DecisionReason.LookedAt, Question);

    // Own-upkeep loss is mandatory. An unknown cost may be higher than the value used for ordinary scoring.
    internal static int UpkeepManaValue(Player viewer, Player owner) => owner.Zones.Library.CardsView switch
    {
        [] => 0,
        [var top, ..] when SeatCardView.Of(viewer, top).MayKnowFace => SpellManaValue.Of(top),
        _ => 5,
    };
    internal static bool CanLook(GameContext game, EffectDef.LookAndTakeToHand look, IActivatedAbility ability)
    {
        var player = game.Self;
        if (player.Zones.Library.CardsView is not [var top, _, ..]
            || HasPendingActivation(game, ability))
            return false;

        if (!SeatCardView.Of(player, top).MayKnowFace) return true;
        return CardKindPhrase.Matches(look.What, top) || look.SingleRest != EffectDef.LookRemainder.Stay
            && DiscardShown(player, top);
    }

    private static bool HasPendingActivation(GameContext game, IActivatedAbility ability) =>
        game.Stack.GetAll().Any(waiting => waiting is ActivatedAbility pending && ReferenceEquals(pending.Source, ability.Source));

    internal static bool RevealPayoff(GameContext game, ICard? source, EffectDef payoff) =>
        payoff.WantsTopReveal(game, source);

    internal static bool GoodCreatureSweep(GameContext game, int damage)
    {
        var score = 0;
        foreach (var player in game.AllPlayers)
        {
            var sign = ContextOpponents.AreOpposed(game.Self, player) ? 1 : -1;
            foreach (var permanent in player.Zones.Battlefield.CardsView.OfType<Permanent>())
                if (permanent.IsPresentOnBattlefield && permanent.IsEffectivelyCreature()
                    && permanent.GetEffectiveToughness() <= damage)
                    score += sign;
        }
        return score > 0;
    }

    internal static bool DiscardShown(Player player, ICard top)
    {
        var (lands, colors) = OutsideCardPolicy.ManaFor(player);
        return OutsideCardPolicy.IsLand(top) ? lands >= 7
            : OutsideCardPolicy.Rank(player, top, lands, colors, nextTurn: true) <= 1;
    }

    internal static int ForParley(EffectDef.RevealTopBatch reveal, in AttackInstructionWorth worth)
    {
        if (ParleyRow.Reward(reveal) is not { } payoff) return 0;
        var controller = worth.Controller;
        var viewer = worth.Actor;
        if (controller.Zones.Library.Count == 0) return worth.ForController(-100);
        var seats = controller.Game?.Players ?? [];
        var expected = 0;
        var draws = 0;
        foreach (var seat in seats)
        {
            if (!seat.IsInGame) continue;
            if (seat.Zones.Library.CardsView is [var top, ..])
                expected += SeatCardView.Of(viewer, top).MayKnowFace
                    ? CurrentCharacteristics.HasType(top, CardType.Land) ? 0 : 2
                    : 1;
            draws += ContextOpponents.AreOpposed(controller, seat) ? -1 : 1;
        }

        var tokens = payoff.CreationPart(_ => 1);
        return worth.ForController(expected * (tokens is null ? 1 : 2) + 3 * draws);
    }

    internal static int ForPlacement(EffectDef.RevealTopAndPlace reveal, Player viewer, Player controller, ICard source)
    {
        if (controller.Zones.Library.Count == 0 || reveal.Then is not { } then) return 0;
        var probe = new LibraryTakeProbe(controller, source, 0, null, [])
            { RevealedManaValue = ManaValue(viewer, controller) };
        return CreatureSacrificeActivationPolicy.PointsPerCard + then.LifeChange(probe, controller);
    }

    // CR 401.2. Use a typical mana value while the seat cannot see the top.
    internal static int ManaValue(Player viewer, Player owner) => owner.Zones.Library.CardsView switch
    {
        [] => 0,
        [var top, ..] when SeatCardView.Of(viewer, top).MayKnowFace => SpellManaValue.Of(top),
        _ => 3,
    };
}
