using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed record CastPriceChoice(OneOfAdditionalCost Cost, ICard? Spell, GameContext Game);

/// <summary>CR 601.2b: compare payable branches using the caster's own resources and the public board.</summary>
internal static class PriceBranchValue
{
    private const int Unacceptable = 1000;

    // More than any card or permanent, less than losing at once.
    private const int Reckless = 100;

    internal static CostOption Choose(CastPriceChoice choice, IReadOnlyList<CostOption> options) =>
        Best(choice, options, choice.Spell is { } spell ? choice.Game.Stack.FindCast(spell)?.Alternative : null)!;

    // CR 601.2b: a priority offer can still carry the answers from a previous cast of this card.
    internal static IAdditionalCost? Payment(GameContext game, ICard spell, IAlternativeCost? alternative, IAdditionalCost cost)
    {
        if (cost is not OneOfAdditionalCost choice) return cost;
        if (game.Stack.FindCast(spell) is not null && choice.ChosenOption is not null)
            return choice.ChosenCost ?? (choice.ManaAddedToTotal(game.Self, spell) is not null ? choice : null);

        using var unchosen = CastPipeline.UnchosenCostOptions.Of([choice]);
        var self = game.Self;
        var availability = ManaOf(self);
        return Select(choice);

        IAdditionalCost? Select(OneOfAdditionalCost branch)
        {
            var payable = SacrificeCostPrompt.PayableOptions([branch], 0, self, spell, CanPay);
            if (Best(new(branch, spell, game), payable, alternative) is not { } option) return null;
            if (option.IsMana) return new OneOfAdditionalCost([], branch.ManaOption);
            if (branch.CostAt(option.Index) is not OneOfAdditionalCost nested) return branch.CostAt(option.Index);

            branch.ChooseOption(option.Index);
            try { return Select(nested); }
            finally { branch.ChooseOption(null); }
        }

        bool CanPay()
        {
            var total = TotalCost.ForCast(spell, self, game.AllPlayers, alternative, [choice], activePlayer: game.ActivePlayer);
            return Payable(availability, total.Match, total.Spend);
        }
    }

    private static CostOption? Best(CastPriceChoice choice, IEnumerable<CostOption> options, IAlternativeCost? alternative) =>
        options.MinBy(option => Points(choice, choice.Cost, option, alternative));

    private static ManaAvailability ManaOf(Player self) => new(PaymentContext.For(self), BotManaPolicy.MayTapOrSpend);

    private static bool Payable(ManaAvailability mana, ManaCost cost, ManaSpendContext spend) =>
        mana.CanPayWithAnySource(cost, spend) == ManaAffordability.Payable;

    private static int Points(CastPriceChoice choice, OneOfAdditionalCost cost, CostOption option, IAlternativeCost? alternative)
    {
        var self = choice.Game.Self;
        if (option.IsMana && cost.ManaOption is { } mana)
        {
            if (choice.Spell is not { } spell) return 1;
            var availability = ManaOf(self);
            var basePrice = StaticSpellPrice.Forecast(choice.Game, self, spell, alternative, null);
            var withMana = CostReduction.TotalCost(spell, self, choice.Game.AllPlayers, alternative,
                [new OneOfAdditionalCost([], mana)], activePlayer: choice.Game.ActivePlayer);
            foreach (var card in self.Zones.Hand.CardsView)
            {
                if (ReferenceEquals(card, spell) || CurrentCharacteristics.HasType(card, CardType.Land)) continue;
                var next = StaticSpellPrice.Forecast(choice.Game, self, card, null, null);
                if (Payable(availability, basePrice.Combine(next), ManaSpendContext.None)
                    && !Payable(availability, withMana.Combine(next), ManaSpendContext.None))
                    return 4;
            }
            return 0;
        }

        return cost.CostAt(option.Index) switch
        {
            OneOfAdditionalCost nested => nested.CostOptions
                .Where(arm => nested.CanPayOption(self, choice.Spell, arm.Index))
                .Select(arm => Points(choice, nested, arm, alternative)).DefaultIfEmpty(Unacceptable).Min(),
            BeholdAdditionalCost behold when behold.EligibleCards(self).Any(card => card.IsPresentOnBattlefield) => 0,
            RevealACardAdditionalCost or BeholdAdditionalCost => 1,
            PayLifeAdditionalCost life => Rules.LifePayment.IsLethal(self, life.Amount) ? Unacceptable
                : SacrificeSituation.LifeOpensALethalAttack(self, choice.Game.AllPlayers, life.Amount, Answered()) ? Reckless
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

        // A spell with a target deals with one attacker (CR 601.2c: it isn't named yet).
        int Answered() => choice.Spell is { } spell
            && choice.Game.SpellDefinitions?.Invoke(spell, self) is { TargetRequests.Count: > 0 } ? 1 : 0;

        int CardValue(ICard card) => DiscardCostPolicy.IsSurplusLand(self, card) ? 2 : 6;

        static int PermanentValue(Permanent permanent) => Math.Max(2, SacrificeTradePolicy.CostOfGivingUp(permanent));

        int KeepBlockers(IEnumerable<Permanent> permanents, Func<Permanent, int> value)
        {
            var chosen = permanents.ToArray();
            return SacrificeSituation.OpensALethalAttack(self, choice.Game.AllPlayers, chosen) ? Unacceptable : chosen.Sum(value);
        }
    }
}
