using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 702.117a. Sequence two worthwhile spells when the first makes the second cheaper.</summary>
internal sealed class OpenSurgeFirst() : CastSetup(30, 30)
{
    internal override bool Prefers(GameContext game, CastSetupBid first, CastSetupBid next)
    {
        if (next is not { Card.Zone: ZoneType.Hand, Alternative: null }
            || ReferenceEquals(first.Card, next.Card)
            || TurnCastPrice.For(next.Card, game.AllPlayers, game.TurnState) is not SurgeAlternativeCost surge
            || surge.IsLegalInContext(game.Self)
            || first.CostIn(game).CheapestTotal >= next.CostIn(game).CheapestTotal) return false;

        var after = CostReduction.TotalCost(next.Card, game.Self, game.AllPlayers, surge, activePlayer: game.ActivePlayer);
        return after.CheapestTotal < next.CostIn(game).CheapestTotal
            && CastJudge.CanFundBoth(PaymentContext.For(game.Self).Search, game.Self, first.CostIn(game), after);
    }
}
