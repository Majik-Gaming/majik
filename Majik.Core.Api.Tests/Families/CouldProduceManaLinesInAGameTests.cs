using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games play each claimed card under its controller: first with only lands its line does not read, where it taps
/// for no mana (CR 106.5, 605.2), then with the lands it reads, where it makes exactly the types they could produce
/// (CR 106.7). Every land outside the scope makes a color none inside does. The same games run with the card taken from
/// its owner (CR 108.3, 109.5), at three seats, where "an opponent" is either of two (CR 102.3), and as a token copy
/// (CR 707.2). A replacement that changes what a land would make changes what the card makes (CR 106.7, 614.1a).
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(CouldProduceManaFamily))]
[PlaysFamily(CouldProduceManaFamily.FamilyName)]
public sealed class CouldProduceManaLinesInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + CouldProduceManaFamily.FamilyName;
    private const string Opponents = CouldProduceManaFamily.AnOpponentsLand;
    private const string Yours = CouldProduceManaFamily.YourLand;
    private const string Basics = CouldProduceManaFamily.YourBasicLand;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static CouldProduceManaFamily Family => FamilyRegistry.Reader<CouldProduceManaFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new CouldProduceManaProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedLine(string name) => PlayCard(name, Variant.Plain);

    [Fact]
    public void TheFamilyClaimsEightCardsAndTheirCitationsRoundTrip()
    {
        Family.PlayedCards().Should().BeEquivalentTo("Exotic Orchard", "Fellwar Stone", "Harvester Druid", "Naga Vitalist",
            "Quirion Explorer", "Reflecting Pool", "Star Compass", "Sylvok Explorer");
        foreach (var line in Family.All())
        {
            var card = EmbeddedCardRepository.Shared.GetByName(line.Card)!;
            Family.TryRender(line.Reading).Should().Be(line.Text, line.Card);
            Family.Uncite(Family.Cite(line.Reading), card).Should().Be(line.Reading, line.Card);
        }
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Opponents)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Yours)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Basics)]
    public Task Baseline_EveryReadingMakesExactlyWhatItsLandsCouldProduce(LineReading reading) =>
        ProofRunner.For(new CouldProduceManaProof()).Baseline(reading);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Opponents)]
    [InlineData(Yours)]
    [InlineData(Basics)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Opponents)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Yours)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Basics)]
    public Task ControlChange_TheControllerAndNotTheOwnerIsYou(string partition) =>
        new CouldProduceManaProof().Sweep(partition, Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Opponents)]
    [InlineData(Yours)]
    [InlineData(Basics)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Opponents, Wording = "an opponent")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Yours)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Basics)]
    public Task ThreeSeats_EitherOpponentsLandsCountAndOnlyWhereTheLineSays(string partition) =>
        new CouldProduceManaProof().Sweep(partition, Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Opponents)]
    [InlineData(Yours)]
    [InlineData(Basics)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Opponents)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Yours)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Basics)]
    public Task Copy_TheTokensControllerReadsTheirOwnScope(string partition) =>
        new CouldProduceManaProof().Sweep(partition, Variant.Copy, PlayCard, output);

    // CR 106.7, 614.1a, 616.1 — the replaced mana is what the land could produce. False Dawn, cast by the player whose
    // lands the card reads, turns their Forest's {G} into {W}; a Wastes' {C} stays.
    [Theory]
    [InlineData("Exotic Orchard", true, "W")]
    [InlineData("Fellwar Stone", true, "W")]
    [InlineData("Quirion Explorer", true, "W")]
    [InlineData("Sylvok Explorer", true, "W")]
    [InlineData("Reflecting Pool", false, "WC")]
    [InlineData("Naga Vitalist", false, "WC")]
    [InlineData("Harvester Druid", false, "W")]
    [InlineData("Star Compass", false, "W")]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Opponents)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Yours)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Basics)]
    public async Task Replacement_TheReplacedManaIsWhatTheLandsCouldProduce(string name, bool opponents, string made)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(name);
        var theirs = opponents ? table.Foe : table.You;
        CouldProduceManaGames.Place(game, theirs, ["Forest", "Wastes"]);
        var dawn = game.Place(theirs, "False Dawn", ZoneType.Hand);
        game.SetTurn(theirs);
        game.AddMana(theirs, "1W");
        (await game.CastAsync(theirs, dawn)).Should().BeTrue();
        await game.ResolveAsync();
        game.SetTurn(table.You);

        (await CouldProduceManaGames.TapForEach(game, table.You, source)).Should().Be(made);
    }

    // CR 302.6 — a creature that just arrived cannot pay {T}, whether the set has a type in it or not.
    [Theory]
    [InlineData("Harvester Druid")]
    [InlineData("Naga Vitalist")]
    [InlineData("Quirion Explorer")]
    [InlineData("Sylvok Explorer")]
    public async Task ACreatureThatJustArrived_CannotBeTapped(string name)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Mountain");
        var creature = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();

        foreach (var ability in creature.Abilities.OfType<ManaAbility>().ToArray())
            await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(creature, ability));

        creature.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    private static async Task PlayCard(string name, Variant variant)
    {
        var printed = Family.LinesOf(name).Should().ContainSingle().Which;
        var (scope, kind) = (printed.Reading.Parameters.Split(';')[0], printed.Reading.Parameters.Split(';')[1]);
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(name);
        var you = table.You;
        var opponents = game.Players.Where(player => player != you).ToArray();

        // The lands the line reads come second. A third seat's land is as much an opponent's as the second's.
        var outside = new List<(Player Seat, string[] Lands)>();
        var inside = new List<(Player Seat, string[] Lands)>();
        (scope == "opponent" ? outside : inside).Add((you, scope == "basic" ? ["Forest", "Wastes"] : CouldProduceManaGames.Mine));
        if (scope == "basic") outside.Add((you, ["Dimir Guildgate"]));
        var theirs = scope == "opponent" ? inside : outside;
        theirs.Add((opponents[0], CouldProduceManaGames.Theirs));
        if (opponents.Length > 1) theirs.Add((opponents[1], ["Plains"]));

        foreach (var (seat, lands) in outside) CouldProduceManaGames.Place(game, seat, lands);
        CouldProduceManaGames.Usable(game, source).Should().ContainSingle($"{name} reads none of these lands")
            .Which.ManaGenerated.IsZero.Should().BeTrue();
        (await CouldProduceManaGames.TapForEach(game, you, source)).Should().BeEmpty();

        foreach (var (seat, lands) in inside) CouldProduceManaGames.Place(game, seat, lands);
        var expected = (scope, kind) switch
        {
            ("opponent", "colors") => opponents.Length > 1 ? "WR" : "R",
            ("you", "colors") => "UBG",
            ("you", "types") => "UBGC",
            ("basic", "colors") => "G",
            _ => throw new NotSupportedException($"No card prints {printed.Reading.Parameters}."),
        };
        (await CouldProduceManaGames.TapForEach(game, you, source)).Should().Be(expected, name);
        source.Controller.Should().BeSameAs(you);
    }
}
