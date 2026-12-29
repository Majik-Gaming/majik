using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 118.8: the trade includes the face's printed payment, even when its mana cost is waived.</summary>
internal sealed class HoldRequiredCastPayment() : CastHold(135, 35)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        HasPayment(cast.Card) && Holds(cast.Game, cast.Card, cast.Definition, cast.Alternative, cast.Additional);

    internal static bool HasPayment(ICard card)
    {
        if (card is not Card { Definition: { } printed } source) return false;
        var face = printed.AnnouncedFace(source) ?? printed.Faces[0];
        for (var i = 0; i < face.Abilities.Count; i++)
            if (face.Abilities[i] is CastWayDef) return true;
        return false;
    }

    internal static bool Holds(GameContext game, ICard card, SpellDefinition? definition,
        IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? additional)
    {
        if (definition is null) return false;
        var self = game.Self;
        var life = 0;
        var price = 0;
        foreach (var cost in definition.AdditionalCostsOrEmpty)
        {
            switch (cost)
            {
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
        var gain = definition.Effect switch
        {
            EffectDef.Draw { Count: QuantityDef.Fixed draw } => draw.Value > self.Zones.Library.Count
                ? 0 : draw.Value * CreatureSacrificeActivationPolicy.PointsPerCard,
            EffectDef.CounterSpell => CounterValue(game, card, definition),
            _ => (int?)null,
        };
        return gain is { } known && known < price;
    }

    private static int CardGivenUp(Player self, ICard card) =>
        DiscardCostPolicy.IsSurplusLand(self, card) ? 1 : CreatureSacrificeActivationPolicy.PointsPerCard;

    private static int CounterValue(GameContext game, ICard card, SpellDefinition spell)
    {
        var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true);
        return spell.TargetRequests.SelectMany(request => TargetEvaluator.Candidates(request.Spec, game, chooser))
            .OfType<Spells.ISpell>().Where(target => target.Controller != game.Self && target.Card is not null)
            .Select(target => SacrificeTradePolicy.CardValue(target.Card) + 2).DefaultIfEmpty().Max();
    }
}
