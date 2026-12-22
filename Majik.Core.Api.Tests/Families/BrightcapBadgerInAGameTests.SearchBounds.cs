using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game.Offering;
using Majik.Core.Zones;
using Majik.Core.Payments;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 605.3a. A wide board of granted creatures keeps the payment searches bounded, counted in search states:
/// each Saproling has one ability per Brightcap, all alike.</summary>
public sealed class BrightcapBadgerPaymentBoundTests(ITestOutputHelper output)
{
    private const int StateBound = 40_000;

    [Theory]
    [InlineData(10, 3)]
    [InlineData(100, 3)]
    public async Task ManyGrantedCreatures_KeepTheOfferTheCastAndAnImpossibleCostBounded(int saprolings, int forests)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, "Brightcap Badger // Fungus Frolic");
        game.Place(you, "Brightcap Badger // Fungus Frolic");
        for (var i = 0; i < forests; i++) game.Place(you, i % 2 == 0 ? "Forest" : "Island");
        var tokens = Enumerable.Range(0, saprolings).Select(_ => BrightcapBadgerInAGameTests.Saproling(game, you)).ToList();
        foreach (var token in tokens) token.ClearSummoningSickness();
        var sources = saprolings + forests;
        var spells = new Dictionary<string, Card>
        {
            ["all"] = Spell(game, $"{{{sources - 2}}}{{G}}{{G}}"),
            ["few"] = Spell(game, "{2}{G}{G}"),
            ["too much"] = Spell(game, $"{{{sources + 1}}}"),
            ["no colour"] = Spell(game, "{W}{W}"),
        };

        ManaPaymentResolver.ResetSearchStates();
        var legal = PriorityLegalActions.Build(game.Context(you), game.Services.Effects);
        Measure("offer");
        legal.CastableCardIds.Should().Contain([spells["all"].InstanceId, spells["few"].InstanceId])
            .And.NotContain([spells["too much"].InstanceId, spells["no colour"].InstanceId]);

        var request = TestPayments.Request(you, spells["few"].ManaCost, spells["few"]);
        ManaPaymentResolver.ResetSearchStates();
        var plan = request.Proposal;
        Measure("proposal");
        plan.Should().NotBeNull();

        ManaPaymentResolver.ResetSearchStates();
        (await game.CastAsync(you, spells["all"])).Should().BeTrue();
        Measure("cast of everything");
        tokens.Should().OnlyContain(token => token.IsTapped);

        void Measure(string what)
        {
            output.WriteLine($"{saprolings} Saprolings, {what}: {ManaPaymentResolver.SearchStatesTotal} states");
            ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(StateBound, what);
        }
    }

    private static Card Spell(TestGame game, string cost)
    {
        var spell = new Artifact("Grant payment", cost);
        spell.SetController(game.Alice);
        return game.Place(game.Alice, (Card)spell, ZoneType.Hand);
    }
}
