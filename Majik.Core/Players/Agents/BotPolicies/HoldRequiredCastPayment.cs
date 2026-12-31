using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 118.8: the trade includes the face's printed payment, even when its mana cost is waived.</summary>
internal sealed class HoldRequiredCastPayment() : CastHold(135, 35)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        (CastWayDef.RequiredOf(cast.Card) is not null
            || CastWayDef.SelectedGraveyardWay(cast.Card, cast.Alternative, cast.PermissionId) is not null)
        && Holds(cast.Game, cast.Card, cast.Definition, cast.Alternative, cast.Additional, cast.PermissionId);

    internal static bool Holds(GameContext game, ICard card, SpellDefinition? definition,
        IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? additional, string? permissionId = null)
    {
        var graveyard = CastWayDef.SelectedGraveyardWay(card, alternative, permissionId);
        if (definition is null && graveyard is not null) definition = Game.Casting.CastDefinitions.OrPermanent(card, null);
        if (definition is null) return false;
        if (GraveyardPriceValue.Holds(game, graveyard)) return true;
        if (CastJudge.OnlyReachesTheWrongSide(definition, card, game, harmOnly: true)) return true;
        var self = game.Self;
        var life = 0;
        var price = 0;
        var costs = definition.AdditionalCostsOrEmpty.AsEnumerable();
        if (graveyard is not null) costs = costs.Concat(graveyard.Additions().Select(part => part.AsAdditionalCost()));
        foreach (var cost in costs)
        {
            switch (PriceBranchValue.Payment(game, card, alternative, cost))
            {
                // CR 601.2b: with no way to pay, the announced spell would only be taken back.
                case null when new OfferDryRun(game, self.Game?.Services.Effects).WhyNotCast(card, alternative, additional) is not null:
                    return true;
                case PayLifeAdditionalCost payment:
                    life += payment.Amount;
                    break;
                case IChooseCardToDiscardCost discard:
                    var eligible = discard.EligibleDiscards(self).Where(candidate => !ReferenceEquals(candidate, card)).ToArray();
                    if (eligible.Length > 0) price += CardGivenUp(self, DiscardCostPolicy.Choose(self, eligible));
                    break;
                case DiscardCardsAdditionalCost many:
                    price += many.EligibleCards(self).Where(candidate => !ReferenceEquals(candidate, card))
                        .Select(candidate => CardGivenUp(self, candidate)).Order().Take(many.Count).Sum();
                    break;
                case ITapChoiceCost tapping when ReferenceEquals(self, game.ActivePlayer)
                    && SacrificeSituation.OpensALethalAttack(self, game.AllPlayers, BlockersTapped(tapping, card, self)):
                    return true;
                case IRemovesPermanentCost and IChooseCardsCost returning:
                    if (returning.EligibleCards(self).FirstOrDefault() is Permanent returned)
                    {
                        if (SacrificeSituation.OpensALethalAttack(self, game.AllPlayers, [returned])) return true;
                        price += returned.IsToken ? SacrificeTradePolicy.CostOfGivingUp(returned) : 2;
                    }
                    break;
            }
        }

        if (life > 0)
        {
            var cast = new PriorityAction.CastSpell(card, [], AlternativeCost: alternative, AdditionalCosts: additional);
            var total = life + BotLifePolicy.LifePaidBy(cast)
                + BotLifePolicy.PhyrexianLifeNeeded(cast, self, game.AllPlayers, game.ActivePlayer);
            if (Rules.LifePayment.IsLethal(self, total) || graveyard is not null
                && SacrificeSituation.LifeOpensALethalAttack(self, game.AllPlayers, total, answered: 0)) return true;
            price += life;
        }
        if (price == 0) return false;
        // A permanent cast again from the graveyard brings back one card, so it isn't worth two useful ones.
        if (graveyard is not null && definition.Effect is null && price >= 2 * CreatureSacrificeActivationPolicy.PointsPerCard) return true;

        // The existing sacrifice judge values material sacrificed and protects a needed blocker.
        // Compare known draw and counter effects with the other material paid here.
        return definition.Effect?.CastPaymentValue(game, card, definition) is { } gain && gain < price;
    }

    // CR 502.3, 509.1a: what is tapped now cannot block until it untaps. The lands left after the mana are tapped first, and
    // the creature cast takes the place of one blocker.
    private static List<Permanent> BlockersTapped(ITapChoiceCost cost, ICard card, Player self)
    {
        var lands = Rules.SpellManaValue.Of(card);
        var left = cost.EligibleToTap(self).Where(p => !CurrentCharacteristics.HasType(p, CardType.Land) || lands-- <= 0).ToList();
        return TapCostPolicy.TryChoose(new ChoiceRequest(ChoiceKind.PickN, cost.Description, cost.Requirement.Count,
                cost.Requirement.Count, left) { Tap = cost.Requirement }, out var tapped)
            ? tapped.OfType<Permanent>().Where(p => p.IsEffectivelyCreature())
                .Skip(CurrentCharacteristics.HasType(card, CardType.Creature) ? 1 : 0).ToList()
            : [];
    }

    private static int CardGivenUp(Player self, ICard card) =>
        DiscardCostPolicy.IsSurplusLand(self, card) ? 1 : CreatureSacrificeActivationPolicy.PointsPerCard;
}
