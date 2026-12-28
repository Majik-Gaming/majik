using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The counted costs of the simple activated frame in games at two and four seats (CR 118.3, 601.2g-h, 602.2b).</summary>
[Trait("NotAGuard", "games of the new cost rows; reads the family's lines for the named cards only")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each new cost paid by exactly the permanents chosen, and the rules edges of paying it")]
public sealed class CostRowActivationInAGameTests
{
    private static TestGame Seats(int seats)
    {
        var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        return game;
    }

    private static Permanent Put(TestGame game, string name) => (Permanent)game.Place(game.Alice, name);

    // A permanent printing exactly this line, built by the family that reads it.
    private static Permanent Printing(TestGame game, string line)
    {
        var card = new CardEntity { Name = "Cost Fixture", Layout = "normal", TypeLine = "Artifact", ManaCost = "{2}", OracleText = line };
        var family = new SimpleActivationFamily();
        var builder = CardDefinition.Artifact("Cost Fixture", "{2}").WithAbility(family.Define(family.Read(card, line)!)!.Value.Single());
        return game.Place(game.Alice, (Permanent)DefinitionBuild.Build(builder.Build(), game.Alice));
    }

    private static Task<bool> Activate(TestGame game, Permanent source) =>
        game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility));

    private static int Hand(TestGame game) => game.Alice.Zones.Hand.Count;

    public static TheoryData<string, int> Cards()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in new[] { "Shimmer Dragon", "Azami, Lady of Scrolls", "Kumena, Tyrant of Orazca",
            "Keeper of the Nine Gales", "Tradewind Rider", "Larder Zombie", "Soratami Mirror-Mage", "Flooded Shoreline",
            "Serum Tank", "Compulsion", "Tolarian Sentinel" })
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }

        return data;
    }

    /// <summary>Each card's counted line: paid once with the objects its words count, then resolved for its controller.</summary>
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task TheCardsCostIsPaidOnce_AndItsInstructionDone(string name, int seats)
    {
        using var game = Seats(seats);
        OtherLines.SilenceOwnEvents(game);
        var source = Put(game, name);
        var lines = new SimpleActivationFamily().LinesOf(name).Select(found => found.Text).Distinct().ToArray();
        lines.Should().NotBeEmpty(name);
        foreach (var line in lines)
        {
            var run = new SimpleActivationGame(game, game.Alice, source, line);
            run.Arrange();
            await run.PlayAsync();
            run.Check();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APermanentThatJustArrived_AndTheSourceItself_MayBeTapped(int seats)
    {
        using var game = Seats(seats);
        var azami = (Permanent)game.Enter(game.Alice, "Azami, Lady of Scrolls");
        azami.HasSummoningSickness.Should().BeTrue("the test is about a creature that just arrived (CR 302.6)");

        (await Activate(game, azami)).Should().BeTrue();
        await game.ResolveAsync();

        azami.IsTapped.Should().BeTrue();
        Hand(game).Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TapTwo_WithOneUntappedArtifact_IsNotPaid_AndTokensCount(int seats)
    {
        using var game = Seats(seats);
        var dragon = Put(game, "Shimmer Dragon");
        var (stone, tapped) = (Put(game, "Mind Stone"), Put(game, "Ornithopter"));
        tapped.Tap();

        (await Activate(game, dragon)).Should().BeFalse("one untapped artifact is not two (CR 118.3)");
        stone.IsTapped.Should().BeFalse("none of the cost is paid");

        var token = Put(game, "Ornithopter");
        token.IsToken = true;
        (await Activate(game, dragon)).Should().BeTrue();
        (stone.IsTapped, token.IsTapped).Should().Be((true, true));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnArtifactTappedForMana_CannotAlsoPayTheTap(int seats)
    {
        using var game = Seats(seats);
        var source = Printing(game, "{1}, Tap two untapped artifacts you control: Draw a card.");
        source.Tap();
        var (stone, thopter) = (Put(game, "Mind Stone"), Put(game, "Ornithopter"));

        (await Activate(game, source)).Should().BeFalse("the only mana is an artifact the tap cost needs (CR 601.2g-h)");
        (stone.IsTapped, thopter.IsTapped).Should().Be((false, false));

        var forest = Put(game, "Forest");
        (await Activate(game, source)).Should().BeTrue();
        (forest.IsTapped, stone.IsTapped, thopter.IsTapped).Should().Be((true, true, true));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATreasureSacrificedForMana_IsNotOneOfTheTwoSacrificed(int seats)
    {
        using var game = Seats(seats);
        var source = Printing(game, "{1}, Sacrifice two artifacts: Draw a card.");
        var sac = (Permanent)game.Place(game.Alice, "Lotus Petal");

        // The source and the Petal: two artifacts, and the Petal is the only mana.
        new Majik.Core.Game.Offering.OfferDryRun(game.Context(game.Alice), game.Services.Effects)
            .WhyNotActivate(source.Abilities.OfType<ActivatedAbility>().Single())
            .Should().NotBeNull("with the Petal spent on mana one artifact is left (CR 118.3)");
        sac.Zone.Should().Be(ZoneType.Battlefield);

        // With another mana source the Petal is free to be one of the two.
        var forest = Put(game, "Forest");
        (await Activate(game, source)).Should().BeTrue();
        (source.Zone, sac.Zone).Should().Be((ZoneType.Graveyard, ZoneType.Graveyard));
        forest.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SacrificeTwoOther_NeverTakesTheSource(int seats)
    {
        using var game = Seats(seats);
        var source = Printing(game, "Sacrifice two other artifacts: Draw a card.");
        var stone = Put(game, "Mind Stone");

        (await Activate(game, source)).Should().BeFalse("the source is not another (CR 701.21a)");
        stone.Zone.Should().Be(ZoneType.Battlefield);

        var thopter = Put(game, "Ornithopter");
        (await Activate(game, source)).Should().BeTrue();
        (source.Zone, stone.Zone, thopter.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Graveyard, ZoneType.Graveyard));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReturnThree_WithTwoLands_IsNotPaid_AndATappedLandMayBeReturned(int seats)
    {
        using var game = Seats(seats);
        var mage = Printing(game, "Return three lands you control to their owner's hand: Draw a card.");
        var (first, second) = (Put(game, "Forest"), Put(game, "Island"));
        second.Tap();

        (await Activate(game, mage)).Should().BeFalse("two lands are not three (CR 118.3)");
        Hand(game).Should().Be(0);

        var third = Put(game, "Mountain");
        (await Activate(game, mage)).Should().BeTrue();
        new[] { first, second, third }.Should().OnlyContain(land => land.Zone == ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TooFewCounters_IsNotPaid(int seats)
    {
        using var game = Seats(seats);
        var source = Printing(game, "Remove two charge counters from this artifact: Draw a card.");
        Majik.Core.Services.CountersService.Add(source, Majik.Core.Counters.CounterType.Charge, 1);

        (await Activate(game, source)).Should().BeFalse("one counter is not two (CR 118.3)");
        source.Counters.Count(Majik.Core.Counters.CounterType.Charge).Should().Be(1);
    }

    /// <summary>A hundred permanents the cost could take cost the payment check no search over pairs (CR 118.3).</summary>
    [Theory]
    [InlineData("{1}, Tap two untapped artifacts you control: Draw a card.")]
    [InlineData("{1}, Sacrifice two artifacts: Draw a card.")]
    [InlineData("{1}, Return two lands you control to their owner's hand: Draw a card.")]
    public async Task APaymentCheckDoesNotGrowWithPairs(string line)
    {
        var allocations = new List<AllocationMeasurement.Samples>();
        foreach (var many in new[] { 50, 100 })
        {
            using var game = Seats(2);
            var source = Printing(game, line);
            Put(game, "Plains");
            for (var i = 0; i < many; i++) Put(game, line.Contains("lands", StringComparison.Ordinal) ? "Forest" : "Ornithopter");
            var ability = source.Abilities.OfType<ActivatedAbility>().Single();

            var context = game.Context(game.Alice);
            string? refusal = null;
            allocations.Add(AllocationMeasurement.MeasureBytes(() =>
                refusal = new Majik.Core.Game.Offering.OfferDryRun(context, game.Services.Effects).WhyNotActivate(ability)));
            refusal.Should().BeNull(line);
            (await Activate(game, source)).Should().BeTrue();
        }

        // Twice the permanents must cost less than a search that builds their pairs.
        var baseline = allocations[0].ForGrowthBaseline("Payment check with 50 permanents.");
        allocations[1].AtMost(baseline * 3 - 1,
            $"Payment check with 100 permanents against {baseline:N0} bytes for 50.");
    }
}
