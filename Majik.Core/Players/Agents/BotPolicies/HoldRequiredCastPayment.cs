using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 118.8: the trade includes the face's printed payment, even when its mana cost is waived.</summary>
internal sealed class HoldRequiredCastPayment() : CastHold(135, 35)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        CastWayDef.RequiredOf(cast.Card) is not null && Holds(cast.Game, cast.Card, cast.Definition, cast.Alternative, cast.Additional);

    internal static bool Holds(GameContext game, ICard card, SpellDefinition? definition,
        IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? additional)
    {
        if (definition is null) return false;
        if (CastJudge.OnlyReachesTheWrongSide(definition, card, game, harmOnly: true)) return true;
        var self = game.Self;
        var life = 0;
        var price = 0;
        foreach (var cost in definition.AdditionalCostsOrEmpty)
        {
            switch (cost)
            {
                case OneOfAdditionalCost choice when choice.Options.OfType<PayLifeAdditionalCost>()
                    .Any(payment => Rules.LifePayment.IsLethal(self, payment.Amount)):
                    if (!choice.Options.Any(option => option is not PayLifeAdditionalCost
                        && CostWithSource.CanPayForSpell(option, self, card))
                        && (choice.ManaOption is not { } extra || !new ManaAvailability(PaymentContext.For(self))
                            .CanPayOrAnnounceManually(StaticSpellPrice.Forecast(game, self, card, alternative, null).Combine(extra),
                                ManaSpendContext.None))) return true;
                    break;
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
            if (Rules.LifePayment.IsLethal(self, life + BotLifePolicy.LifePaidBy(cast)
                + BotLifePolicy.PhyrexianLifeNeeded(cast, self, game.AllPlayers, game.ActivePlayer))) return true;
            price += life;
        }
        if (price == 0) return false;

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
