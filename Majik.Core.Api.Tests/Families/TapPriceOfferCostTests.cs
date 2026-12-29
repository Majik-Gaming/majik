using FluentAssertions;
using Majik.Core.Costs;
using Majik.Core.Payments;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TapPriceOfferCostTests
{
    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(20)]
    public void MissingWhiteForWarlordsElite_DoesNotReachTheOrderedSearch(int landCount)
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var card = game.Place(caster, "Warlord's Elite", ZoneType.Hand);
        for (var i = 0; i < landCount; i++) game.Place(caster, "Forest");
        var view = game.Context(caster);
        var definition = view.SpellDefinitions!(card, caster)!;
        var total = TotalCost.ForCast(card, caster, view.AllPlayers, additional: definition.AdditionalCostsOrEmpty);
        total.Spend.HasTapChoices.Should().BeTrue();
        var budget = new ManaPaymentResolver.PromptSearchBudget();
        var mana = new ManaAvailability(PaymentContext.For(caster));

        mana.CanPayWithAnySource(total.Match, total.Spend, limit: new(budget)).Should().Be(ManaAffordability.Impossible);
        budget.Used.Should().Be(0, "the fixed coloured pip cannot be paid even with every land reserved for mana");
        bool Offered() => KeywordLines.Offer(game, caster).CastableCardIds.Contains(card.InstanceId);
        Offered().Should().BeFalse();
        if (landCount == 20)
        {
            var unpayable = AllocationMeasurement.MeasureBytes(() => { _ = Offered(); });
            game.Place(caster, "Plains");
            Offered().Should().BeTrue();
            var payable = AllocationMeasurement.MeasureBytes(() => { _ = Offered(); })
                .ForGrowthBaseline();
            unpayable.AtMost(2 * payable);
        }
    }

    [Theory]
    [InlineData("Fear of Exposure", "Forest", 4)]
    [InlineData("Guardian of the Great Door", "Plains", 5)]
    public void ARequiredTapCannotAlsoMakeMana(string name, string land, int oneShort)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        for (var i = 0; i < oneShort; i++) game.Place(game.Alice, land);
        KeywordLines.Offer(game, game.Alice).CastableCardIds.Should().NotContain(card.InstanceId);
        game.Place(game.Alice, land);
        KeywordLines.Offer(game, game.Alice).CastableCardIds.Should().Contain(card.InstanceId);
    }
}
