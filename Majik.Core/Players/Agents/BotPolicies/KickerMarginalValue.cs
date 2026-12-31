using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Players.Agents;

/// <summary>CR 702.33. Prefer an affordable kicker when the extra effect is worth the resources it takes.</summary>
internal sealed class KickerMarginalValue() : CastHold(94, 94)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Additional?.Any(cost => cost is KickerPayment) == true
        && (!CastJudge.WorthKicking(cast.Game, cast.Card, cast.Additional)
            || Bonus(cast.Additional, cast.Self) <= 0);

    internal static double Bonus(IReadOnlyList<IAdditionalCost>? costs, Player caster)
    {
        var score = 0.0;
        if (costs is null) return score;
        foreach (var cost in costs)
        {
            if (cost is not KickerPayment paid) continue;
            // A kicker adds one reward. Object costs use the same price estimate as other optional payments.
            score += 3 * paid.Times;
            foreach (var part in paid.Price.Costs)
                score -= PaymentPoints(part, caster, paid.Times);
            score -= (paid.ManaAddedToTotal(caster, null)?.CheapestTotal ?? 0) * 0.25;
        }
        return score;
    }

    private static int PaymentPoints(Definitions.CostDef part, Player caster, int times) => part switch
    {
        Definitions.CostDef.Sacrifice { Group: null } sacrifice when sacrifice.AsAdditionalCost() is SacrificeFilteredCost cost =>
            cost.EligiblePermanents(caster).Take(cost.SacrificeCount * times).Sum(SacrificeTradePolicy.CostOfGivingUp),
        Definitions.CostDef.ReturnPermanents { Count: 1 } returns when returns.AsAdditionalCost() is IChooseCardsCost cost =>
            cost.EligibleCards(caster).OfType<Permanent>()
                .Take(cost.CardCount * times).Sum(SacrificeTradePolicy.Value),
        _ => part.OptionalPaymentPoints(caster, times) ?? 3 * times,
    };

    internal override PriorityAction.CastSpell? PreferOffer(ICard card, IAlternativeCost? alternative, GameContext game)
    {
        if (card is not Card { PrintedKickers.IsEmpty: false }) return null;
        var dry = new OfferDryRun(game, game.Self.Game?.Services.Effects);
        CastOption? preferred = null;
        var best = 0.0;
        foreach (var way in CastOptions.Candidates(game.Self, game))
        {
            if (way.Card != card || way.Additional?.Any(cost => cost is KickerPayment) != true
                || alternative != way.Alternative && (alternative is null || !CastCosts.SamePrice(alternative, way.Alternative))) continue;
            var score = Bonus(way.Additional, game.Self);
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
