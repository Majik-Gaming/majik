using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 702.35a, 702.187b: value a discard the player can turn into a worthwhile spell.</summary>
internal sealed class DiscardCastWindow() : CastHold(145, 45)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Alternative is MayhemAlternativeCost mayhem
        && !CastJudge.WorthMaking(cast.Game, cast.Card, mayhem, free: false, cast.Definition);

    internal static bool PreferDiscard(GameContext? game, Player owner, ICard card)
    {
        if (game is null || card is not Card printed || !ReferenceEquals(card.Owner, owner)) return false;
        IAlternativeCost? way = printed.PrintedMadnessCost is { HasX: false } madness
            ? new MadnessAlternativeCost(madness) : printed.PrintedMayhem;
        if (way is null) return false;

        // A sorcery-speed mayhem card needs a main phase on this turn; madness can cast during resolution.
        if (way is MayhemAlternativeCost
            && (!ReferenceEquals(game.ActivePlayer, owner) || game.CurrentPhase is StepStateType.End or StepStateType.Cleanup)
            && game.CurrentPhase is { } step && Rules.ActionValidator.WhyCantCastNow(card, owner, false, step) is not null)
            return false;

        var view = game.AsSeenBy(owner);
        if (!CastJudge.WorthMaking(view, card, way, free: false)) return false;
        var price = CostReduction.GetEffectiveCost(card, owner, view.AllPlayers, way.AlternativeManaCost,
            activePlayer: view.ActivePlayer);
        return CastJudge.CanFundBoth(PaymentContext.For(owner).Search, owner, ManaCost.Zero, price);
    }
}
