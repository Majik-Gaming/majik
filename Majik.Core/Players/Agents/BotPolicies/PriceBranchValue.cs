using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed record CastPriceChoice(OneOfAdditionalCost Cost, ICard? Spell, GameContext Game);

/// <summary>CR 601.2b: compare payable branches using the caster's own resources and the public board.</summary>
internal static class PriceBranchValue
{
    private const int Unacceptable = 1000;

    internal static CostOption Choose(CastPriceChoice choice, IReadOnlyList<CostOption> options) =>
        options.MinBy(option => Points(choice, choice.Cost, option))!;

    private static int Points(CastPriceChoice choice, OneOfAdditionalCost cost, CostOption option)
    {
        var self = choice.Game.Self;
        if (option.IsMana && cost.ManaOption is { } mana)
        {
            if (choice.Spell is not { } spell) return 1;
            var availability = new ManaAvailability(PaymentContext.For(self));
            var basePrice = StaticSpellPrice.Forecast(choice.Game, self, spell, null, null);
            foreach (var card in self.Zones.Hand.CardsView)
            {
                if (ReferenceEquals(card, spell) || CurrentCharacteristics.HasType(card, CardType.Land)) continue;
                var both = basePrice.Combine(StaticSpellPrice.Forecast(choice.Game, self, card, null, null));
                if (availability.CanPayOrAnnounceManually(both, ManaSpendContext.None)
                    && !availability.CanPayOrAnnounceManually(both.Combine(mana), ManaSpendContext.None))
                    return 4;
            }
            return 0;
        }

        return cost.CostAt(option.Index) switch
        {
            OneOfAdditionalCost nested => nested.CostOptions
                .Where(arm => nested.CanPayOption(self, choice.Spell, arm.Index))
                .Select(arm => Points(choice, nested, arm)).DefaultIfEmpty(Unacceptable).Min(),
            BeholdAdditionalCost behold when behold.EligibleCards(self).Any(card => card.IsPresentOnBattlefield) => 0,
            RevealACardAdditionalCost or BeholdAdditionalCost => 1,
            PayLifeAdditionalCost life => Rules.LifePayment.IsLethal(self, life.Amount) ? Unacceptable
                : self.LifeTotal - life.Amount <= 5 ? 8 : 2,
            ISacrificeChoiceCost sacrifice => KeepBlockers(sacrifice.EligiblePermanents(self)
                .OrderBy(PermanentValue).Take(sacrifice.SacrificeCount), PermanentValue),
            IChooseCardToDiscardCost discard => discard.EligibleDiscards(self)
                .Where(card => !ReferenceEquals(card, choice.Spell)).Select(CardValue).DefaultIfEmpty(Unacceptable).Min(),
            DiscardCardsAdditionalCost discard => discard.EligibleCards(self)
                .Where(card => !ReferenceEquals(card, choice.Spell)).Select(CardValue).Order().Take(discard.Count).Sum(),
            ITapChoiceCost tap => KeepBlockers(tap.EligibleToTap(self)
                .OrderBy(permanent => permanent.IsEffectivelyCreature()).Take(tap.Requirement.Count), _ => 1),
            MinusCounterOnCreatureAdditionalCost counters => counters.EligibleCards(self).OfType<Permanent>()
                .Select(permanent => Math.Max(2, PermanentValue(permanent) / 2)).DefaultIfEmpty(Unacceptable).Min(),
            ExileGraveyardCardsAdditionalCost or ExileCardsFromGraveyardAdditionalCost => 2,
            _ => 3,
        };

        int CardValue(ICard card) => DiscardCostPolicy.IsSurplusLand(self, card) ? 2 : 6;

        static int PermanentValue(Permanent permanent) => Math.Max(2, SacrificeTradePolicy.CostOfGivingUp(permanent));

        int KeepBlockers(IEnumerable<Permanent> permanents, Func<Permanent, int> value)
        {
            var chosen = permanents.ToArray();
            return SacrificeSituation.OpensALethalAttack(self, choice.Game.AllPlayers, chosen) ? Unacceptable : chosen.Sum(value);
        }
    }
}
