using FluentAssertions;
using Majik.Core.Costs;
using Majik.Core.Payments;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class TapPriceOfferCostTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task DelveGroupsEquivalentGraveyardCardsAndOffersEachOne(int count)
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var card = game.Place(caster, "Gurmag Angler", ZoneType.Hand);
        foreach (var _ in Enumerable.Range(0, count)) game.Place(caster, "Forest", ZoneType.Graveyard);
        game.AddMana(caster, "{6}{B}");
        var total = TotalCost.ForCast(card, caster, game.Players);
        var search = TotalCostPayments.SearchFor(card, caster, total.Mana, total, total.Spend, [],
            TotalCostPayments.KindsOn(card, caster), null, new ManaAvailability(PaymentContext.For(caster)));

        search.Exists().Should().BeTrue();
        search.Questions.Should().BeLessThanOrEqualTo(8, "one group has at most six ways to pay generic mana");
        var offered = 0;
        if (count > 0)
            game.Script(caster).QueueChoice(options =>
            {
                offered = options.Count;
                return [];
            });
        (await game.CastAsync(caster, card)).Should().BeTrue();
        offered.Should().Be(count);
        output.WriteLine($"{count} cards: {search.Questions} affordability calls, {offered} options.");
    }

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
        output.WriteLine($"{landCount} lands: {budget.Used} ordered search states");
        bool Offered() => KeywordLines.Offer(game, caster).CastableCardIds.Contains(card.InstanceId);
        Offered().Should().BeFalse();
        if (landCount == 20)
        {
            var unpayable = AllocationMeasurement.MeasureBytes(() => { _ = Offered(); });
            game.Place(caster, "Plains");
            Offered().Should().BeTrue();
            var payable = AllocationMeasurement.MeasureBytes(() => { _ = Offered(); })
                .ForGrowthBaseline();
            var refusedBytes = unpayable.AtMost(2 * payable);
            output.WriteLine($"Refused offer {refusedBytes:N0} bytes; payable offer {payable:N0} bytes.");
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
