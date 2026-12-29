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

    /// <summary>The card of an effect's discard that the player would then cast, or null: another policy chooses.</summary>
    internal static ICard? Pick(GameContext? game, Player owner, IReadOnlyList<ICard> offered)
    {
        foreach (var card in offered)
            if (PreferDiscard(game, owner, card, offered)) return card;
        return null;
    }

    /// <param name="offered">The cards a discard of several still offers. What it no longer offers is chosen already,
    /// and those casts come first.</param>
    internal static bool PreferDiscard(GameContext? game, Player owner, ICard card, IReadOnlyList<ICard>? offered = null)
    {
        if (game is null || !ReferenceEquals(card.Owner, owner) || WayOf(card) is not { } way) return false;

        // A sorcery-speed mayhem card needs a main phase on this turn; madness can cast during resolution.
        if (way is MayhemAlternativeCost
            && (!ReferenceEquals(game.ActivePlayer, owner) || game.CurrentPhase is StepStateType.End or StepStateType.Cleanup)
            && game.CurrentPhase is { } step && Rules.ActionValidator.WhyCantCastNow(card, owner, false, step) is not null)
            return false;

        var view = game.AsSeenBy(owner);
        if (!CastJudge.WorthMaking(view, card, way, free: false)) return false;
        var search = PaymentContext.For(owner).Search;
        var reserved = view.ManaOwed;
        if (offered is not null)
            foreach (var chosen in owner.Zones.Hand.GetCards())
                if (!offered.Contains(chosen) && WayOf(chosen) is { } earlier && PriceOf(view, chosen, earlier) is var first
                    && CastJudge.CanFundBoth(search, owner, reserved, first))
                    reserved = reserved.Combine(first);
        return CastJudge.CanFundBoth(search, owner, reserved, PriceOf(view, card, way));
    }

    private static IAlternativeCost? WayOf(ICard card) => card is not Card printed ? null
        : printed.PrintedMadnessCost is { HasX: false } madness ? new MadnessAlternativeCost(madness) : printed.PrintedMayhem;

    private static ManaCost PriceOf(GameContext view, ICard card, IAlternativeCost way) =>
        CostReduction.GetEffectiveCost(card, view.Self, view.AllPlayers, way.AlternativeManaCost, activePlayer: view.ActivePlayer);
}
