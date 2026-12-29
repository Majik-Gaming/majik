using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Pay for a discard outlet first when both it and the resulting madness cast are affordable.</summary>
internal sealed class DiscardCastSetup() : CastSetup(20, 20)
{
    internal override bool Prefers(GameContext game, CastSetupBid first, CastSetupBid next)
    {
        if (next.Card is not Card { Zone: ZoneType.Hand, PrintedMadnessCost: { HasX: false } price }
            || ReferenceEquals(first.Card, next.Card)
            || price.CheapestTotal >= next.CostIn(game).CheapestTotal
            || game.SpellDefinitions?.Invoke(first.Card, game.Self) is not { } outlet)
            return false;

        var discards = DiscardsInResolution(outlet.Effect)
            || outlet.AdditionalCostsOrEmpty.Any(cost => cost switch
            {
                DiscardCardsAdditionalCost => true,
                IChooseCardToDiscardCost single when single is not IChooseCostOption => single.EligibleDiscards(game.Self).Contains(next.Card),
                _ => false,
            });
        if (!discards || !CastJudge.WorthMaking(game, next.Card, new MadnessAlternativeCost(price), free: false))
            return false;

        var afterDiscard = CostReduction.GetEffectiveCost(next.Card, game.Self, game.AllPlayers, price,
            activePlayer: game.ActivePlayer);
        return CastJudge.CanFundBoth(PaymentContext.For(game.Self).Search, game.Self, first.CostIn(game), afterDiscard);
    }

    private static bool DiscardsInResolution(EffectDef? effect) =>
        effect is EffectDef.Discard { UpTo: false, UnlessKind: null } or EffectDef.DiscardThenDraw
        || effect is EffectDef.Sequence sequence && sequence.Steps.Any(DiscardsInResolution);
}
