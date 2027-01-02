using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Simulation;

namespace Majik.Core.Players.Agents;

/// <summary>CR 702.33. Prefer an affordable kicker when the extra effect is worth the resources it takes.</summary>
internal sealed class KickerMarginalValue() : CastHold(94, 94)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Additional?.Any(HasMarginalPrice) == true
        && (!CastJudge.WorthKicking(cast.Game, cast.Card, cast.Additional)
            || CostsMoreThanItAdds(cast.Game, cast.Card, cast.Additional));

    internal static bool CostsMoreThanItAdds(GameContext game, ICard card, IReadOnlyList<IAdditionalCost>? costs) =>
        costs?.Any(HasMarginalPrice) == true && Bonus(game, card, costs) <= 0;

    internal static double Bonus(GameContext game, ICard card, IReadOnlyList<IAdditionalCost>? costs)
    {
        if (costs is null) return 0;
        var (reward, price, mana) = (0.0, 0.0, 0);
        var simpleKicker = false;
        var bargain = false;
        foreach (var cost in costs)
        {
            if (cost is KickerAdditionalCost simple)
            {
                simpleKicker = true;
                mana += simple.KickerCost.CheapestTotal;
                continue;
            }
            if (cost is OptionalCastPayment { Price.Kind: OptionalPriceKind.Bargain } optional)
            {
                bargain = true;
                foreach (var part in optional.Price.Costs)
                {
                    if (part.AsAdditionalCost() is not SacrificeFilteredCost sacrifice) continue;
                    var payment = SacrificeTradePolicy.LeastValuableFirst(sacrifice.EligiblePermanents(game.Self))
                        .Take(sacrifice.SacrificeCount).ToArray();
                    if (SacrificeSituation.OpensALethalAttack(game.Self, game.AllPlayers, payment)) return 0;
                    price += payment.Sum(SacrificeTradePolicy.CostOfGivingUp);
                }
                continue;
            }
            if (cost is not KickerPayment paid) continue;
            // A permanent's kicker adds one reward. Object costs use the same price estimate as other optional payments.
            reward += 3 * paid.Times;
            foreach (var part in paid.Price.Costs)
                price += part.KickerPaymentPoints(game.Self, paid.Times);
            mana += paid.ManaAddedToTotal(game.Self, null)?.CheapestTotal ?? 0;
        }
        if (bargain)
        {
            // CR 601.2f: the linked price can save mana even when it changes no instruction.
            var plain = CostReduction.TotalCost(card, game.Self, game.AllPlayers);
            var withBargain = CostReduction.TotalCost(card, game.Self, game.AllPlayers, additional: costs);
            var saving = Math.Max(0, plain.CheapestTotal - withBargain.CheapestTotal);
            var gain = KickedSpellWorth.Gain(game, card, costs) ?? EntryGain(game, card, costs) ?? 0;
            return (gain + saving * 0.25) * CreatureSacrificeActivationPolicy.PointsPerCard - price;
        }
        if (reward == 0 && !simpleKicker) return 0;
        // The simple mana offer already has a ranking for spells. Include the entry reward for either offer shape.
        var cardsAdded = (reward > 0 ? KickedSpellWorth.Gain(game, card, costs) : null) ?? EntryGain(game, card, costs);
        return cardsAdded is { } cards
            ? (cards - mana * 0.25) * CreatureSacrificeActivationPolicy.PointsPerCard - price
            : reward > 0 ? reward - mana * 0.25 - price : 0;
    }

    private static double? EntryGain(GameContext game, ICard card, IReadOnlyList<IAdditionalCost> costs)
    {
        if (card is not Permanent entrant) return null;
        var kicks = KickerChoices.Of(costs);
        var bargain = LinkedCastChoice.Has(costs, OptionalPriceKind.Bargain);
        double? benefit = null;
        foreach (var ability in entrant.Abilities)
        {
            if (ability is not TriggeredAbility { Program: TriggerProgram.FrameProgram
                { Frame: { When: TriggerDef.EntersSelf, If: ConditionDef.SourceWasKicked condition } frame } }
                || !condition.Matches(kicks, bargain)) continue;
            var worth = frame.Effect.KickedEntryWorth(game, entrant);
            if (worth is null && condition.LinkedPrice == OptionalPriceKind.Bargain)
                worth = KickedSpellWorth.EntryGain(game, entrant, frame);
            if (worth is { } modeled) benefit = (benefit ?? 0) + modeled;
        }
        return benefit;
    }

    private static bool HasMarginalPrice(IAdditionalCost cost) =>
        cost is KickerPayment or OptionalCastPayment { Price.Kind: OptionalPriceKind.Bargain };

    internal override PriorityAction.CastSpell? PreferOffer(ICard card, IAlternativeCost? alternative, GameContext game)
    {
        if (card is not Card concrete || concrete.PrintedKickers.IsEmpty
            && (OptionalCastPriceDef.FaceOf(card) is not { } face || OptionalCastPriceDef.Of(face)?.Kind != OptionalPriceKind.Bargain))
            return null;
        var dry = new OfferDryRun(game, game.Self.Game?.Services.Effects);
        CastOption? preferred = null;
        var best = 0.0;
        foreach (var way in CastOptions.Candidates(game.Self, game))
        {
            if (way.Card != card || way.Additional?.Any(cost => HasMarginalPrice(cost) || cost is KickerAdditionalCost) != true
                || alternative != way.Alternative && (alternative is null || !CastCosts.SamePrice(alternative, way.Alternative))) continue;
            var score = Bonus(game, card, way.Additional);
            if (score <= best || !CastJudge.WorthKicking(game, card, way.Additional)
                || dry.Offer(way) is not { } legal) continue;
            preferred = legal;
            best = score;
        }
        return preferred is not { } paid ? null
            : new PriorityAction.CastSpell(card, [], AlternativeCost: paid.Alternative, AdditionalCosts: paid.Additional,
                MdfcBackFace: paid.BackFace)
            {
                ZonePermissionId = paid.ZonePermissionId,
                LibraryHaste = paid.LibraryHaste,
                PermissionOfferId = paid.Id,
            };
    }
}
