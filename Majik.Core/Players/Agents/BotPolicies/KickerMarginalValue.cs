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
            || CostsMoreThanItAdds(cast.Game, cast.Card, cast.Additional));

    internal static bool CostsMoreThanItAdds(GameContext game, ICard card, IReadOnlyList<IAdditionalCost>? costs) =>
        costs?.Any(cost => cost is KickerPayment) == true && Bonus(game, card, costs) <= 0;

    internal static double Bonus(GameContext game, ICard card, IReadOnlyList<IAdditionalCost>? costs)
    {
        if (costs is null) return 0;
        var (reward, price, mana) = (0.0, 0.0, 0);
        foreach (var cost in costs)
        {
            if (cost is not KickerPayment paid) continue;
            // A permanent's kicker adds one reward. Object costs use the same price estimate as other optional payments.
            reward += 3 * paid.Times;
            foreach (var part in paid.Price.Costs)
                price += part.KickerPaymentPoints(game.Self, paid.Times);
            mana += paid.ManaAddedToTotal(game.Self, null)?.CheapestTotal ?? 0;
        }
        if (reward == 0) return 0;
        // A spell's kicked form is compared with its plain one on this board.
        return KickedSpellWorth.Gain(game, card, costs) is { } cards
            ? (cards - mana * 0.25) * CreatureSacrificeActivationPolicy.PointsPerCard - price
            : reward - mana * 0.25 - price;
    }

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
