using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The six scenarios of "This land enters tapped unless you have N or more opponents."" (CR 614.1d, 614.12).</summary>
[Trait("Category", "Guard")]
public sealed class EntersTappedUnlessOpponentCountProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.enters-tapped-unless-opponent-count";
    private const string Card = "Bountiful Promenade";

    private static EntersTappedUnlessOpponentCountProof Proof() => new();

    private static CardEntity Land(string text) => new() { Name = "Fixture Land", TypeLine = "Land", OracleText = text };

    [Fact]
    public void EveryPrintingOfTheLine_ReadsRoundTripsAndCites()
    {
        var family = FamilyRegistry.Reader<EntersTappedUnlessOpponentCountFamily>();
        var lines = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.RecordText)))
            .Where(l => Regex.IsMatch(l.RecordText, @" enters tapped unless you have [a-z]+ or more opponents\.$")).ToList();
        lines.Should().HaveCount(10);

        foreach (var (card, text) in lines)
        {
            var reading = Assert.IsType<LineReading>(family.Read(card, text));
            (reading.Parameters, reading.Self, reading.Rest).Should().Be(("2", "land", null));
            family.TryRender(reading).Should().Be(text);
            family.Uncite(family.Cite(reading), card).Should().Be(reading);
        }
    }

    [Theory]
    [InlineData("three", 3)]
    [InlineData("twenty", 20)]
    public void AnotherNumber_IsReadAsItsOwnParameter(string word, int number)
    {
        var text = $"This land enters tapped unless you have {word} or more opponents.";
        var family = new EntersTappedUnlessOpponentCountFamily();
        var reading = family.Read(Land(text), text)!;

        reading.Parameters.Should().Be(number.ToString(CultureInfo.InvariantCulture));
        family.TryRender(reading).Should().Be(text);
        family.Define(reading)!.Value.Single().Should().Be(new EntersTappedUnlessDef(new OpponentsAtLeast(number)));
    }

    [Theory]
    [InlineData("This creature enters tapped unless you have two or more opponents.")]
    [InlineData("This land enters tapped unless a player has two or more opponents.")]
    [InlineData("This land enters tapped unless you have two or fewer opponents.")]
    [InlineData("This land enters tapped unless you have two opponents.")]
    [InlineData("This land enters tapped unless you have an opponent.")]
    [InlineData("This land enters tapped unless you have one or more opponents.")]
    [InlineData("This land enters tapped unless you have zero or more opponents.")]
    [InlineData("This land enters tapped unless you have 2 or more opponents.")]
    [InlineData("This land enters tapped unless you have twenty-one or more opponents.")]
    [InlineData("This land enters tapped unless you control two or more opponents.")]
    [InlineData("This land enters tapped unless you have two or more opponents. You gain 1 life.")]
    [InlineData("You may have this land enter tapped unless you have two or more opponents.")]
    public void OtherWordings_DoNotReadAsThisFamily(string text) =>
        new EntersTappedUnlessOpponentCountFamily().Read(Land(text), text).Should().BeNull();

    [Fact]
    public void OnlyAOneFacedLandWithTheLineAsItsOwnParagraph_IsRead()
    {
        const string text = "This land enters tapped unless you have two or more opponents.";
        var family = new EntersTappedUnlessOpponentCountFamily();

        family.Read(Land(text), text).Should().NotBeNull();
        family.Read(null, text).Should().BeNull();
        family.Read(new CardEntity { Name = "Fixture Rock", TypeLine = "Artifact", OracleText = text }, text).Should().BeNull();
        family.Read(new CardEntity { Name = "Fixture // Land", TypeLine = "Land // Land", OracleText = text }, text).Should().BeNull();
        family.Read(Land("Choose one —\n• " + text + "\n• Draw a card."), text).Should().BeNull("a mode is scoped");
    }

    [Theory]
    [InlineData("another-family", "2", "land", null)]
    [InlineData("enters-tapped-unless-opponent-count", "1", "land", null)]
    [InlineData("enters-tapped-unless-opponent-count", "0", "land", null)]
    [InlineData("enters-tapped-unless-opponent-count", "021", "land", null)]
    [InlineData("enters-tapped-unless-opponent-count", "21", "land", null)]
    [InlineData("enters-tapped-unless-opponent-count", "2", "artifact", null)]
    [InlineData("enters-tapped-unless-opponent-count", "2", null, null)]
    [InlineData("enters-tapped-unless-opponent-count", "2", "land", "you gain 1 life")]
    public void UnsupportedReadings_HaveNoDefinition(string family, string parameters, string? self, string? rest)
    {
        var reading = new LineReading(family, parameters, self, rest);
        var reader = new EntersTappedUnlessOpponentCountFamily();

        reader.TryRender(reading).Should().BeNull();
        reader.Define(reading).Should().BeNull();
    }

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_EveryPrintedNumber_ThroughTheDefinition(string number) =>
        ProofRunner.For(Proof()).Baseline(new LineReading("enters-tapped-unless-opponent-count", number, "land"));

    [Theory]
    [InlineData("3")]
    [InlineData("4")]
    public Task AnotherNumber_PlaysByItsOwnNumber(string number) => Baseline_EveryPrintedNumber_ThroughTheDefinition(number);

    [Fact]
    public void ThePool_PrintsOneNumber() => Proof().PoolReadings.Select(row => row.Parameters).Should().Equal("2");

    [Fact]
    public void TheReadingAndItsMutants_AreAudited()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToList();
        Benchmark.Within(TimeSpan.FromSeconds(30), () => Task.Run(async () =>
        {
            FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
            (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
            (await FamilyAudit.Mutations([family])).Should().BeEmpty();
            (await FamilyAudit.LineRemovals([family])).Should().BeEmpty();
        }).GetAwaiter().GetResult(), elapsed => output.WriteLine($"audit in {elapsed.TotalMilliseconds:F0} ms"));
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_TheControllersOpponentsAreCounted() =>
        Proof().Sweep("", Variant.ControlChange, EntersTappedUnlessOpponentsLinesInAGameTests.Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_EachClaimedLandCountsTheOpponentsStillThere() =>
        Proof().Sweep("", Variant.ThreeSeats, EntersTappedUnlessOpponentsLinesInAGameTests.Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_ATokenCopyIsJudgedAsItEnters() =>
        Proof().Sweep("", Variant.Copy, EntersTappedUnlessOpponentsLinesInAGameTests.Plays, output);

    /// <summary>CR 614.1, 616.1 — Thalia taps an opponent's nonbasic land whatever the land's own condition says.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task Replacement_AnotherEffectsTapStays(bool met)
    {
        using var game = new TestGame(carol: met ? new() : null);
        for (var i = 0; i < (met ? 8 : 0); i++) game.Place(game.Bob, "Forest");
        await game.EnterAsync(game.Bob, "Thalia, Heretic Cathar");

        var card = (Permanent)await game.EnterAsync(game.Alice, Card);

        card.IsTapped.Should().BeTrue();
    }
}

public sealed class EntersTappedUnlessOpponentCountProof : WholeLineProof<EntersTappedUnlessOpponentCountFamily>
{
    private static int Number(LineReading node) => int.Parse(node.Parameters, CultureInfo.InvariantCulture);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Fixture Land", TypeLine = "Land", OracleText = Family.TryRender(node),
    };

    // The board follows the printed number, not the reading played: a mutant is asked the same questions.
    public override void Arrange(LineReading node, Scene scene) => scene.Facts["number"] = Number(node);

    // Two entries at a table of one more seat than the number: with one opponent gone, and with all of them there.
    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var number = (int)scene.Facts["number"]!;
        foreach (var met in new[] { false, true })
        {
            using var game = Table.New(atLeast: number + 1);
            if (!met) game.Game.Leave(game.Players[number], LeaveReason.Conceded);
            scene.Facts[met ? "at" : "below"] = (await Enter(node, game, game.Alice, omitLine)).IsTapped;
        }
    }

    private async Task<Permanent> Enter(LineReading node, TestGame game, Majik.Core.Players.Player you, bool omitLine)
    {
        var definition = CardDefinition.Land("Fixture Land");
        if (!omitLine) definition.WithAbility(Family.Ability(node));
        return (Permanent)await game.EnterAsync(you, (Card)DefinitionBuild.Build(definition.Build(), you));
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        scene.Facts["below"].Should().Be(true, "one short of the number");
        scene.Facts["at"].Should().Be(false, "the number is met");
        after[0].Life.Should().Be(before[0].Life);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
    [
        node with { Parameters = (Number(node) + 1).ToString(CultureInfo.InvariantCulture) },
        node with { Parameters = (Number(node) - 1).ToString(CultureInfo.InvariantCulture) },
    ];
}

/// <summary>The six scenarios of "This land enters tapped unless your opponents control N or more lands."" (CR 614.1d, 614.12).</summary>
[Trait("Category", "Guard")]
public sealed class EntersTappedUnlessOpponentsLandsProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.enters-tapped-unless-opponents-lands";
    private const string Card = "Turbulent Fen";

    private static EntersTappedUnlessOpponentsLandsProof Proof() => new();

    private static CardEntity Land(string text) => new() { Name = "Fixture Land", TypeLine = "Land", OracleText = text };

    [Fact]
    public void EveryPrintingOfTheLine_ReadsRoundTripsAndCites()
    {
        var family = FamilyRegistry.Reader<EntersTappedUnlessOpponentsLandsFamily>();
        var lines = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.RecordText)))
            .Where(l => Regex.IsMatch(l.RecordText, @" enters tapped unless your opponents control [a-z]+ or more lands\.$")).ToList();
        lines.Should().HaveCount(8);

        foreach (var (card, text) in lines)
        {
            var reading = Assert.IsType<LineReading>(family.Read(card, text));
            (reading.Parameters, reading.Self, reading.Rest).Should().Be(("8", "land", null));
            family.TryRender(reading).Should().Be(text);
            family.Uncite(family.Cite(reading), card).Should().Be(reading);
        }
    }

    [Theory]
    [InlineData("three", 3)]
    [InlineData("twenty", 20)]
    public void AnotherNumber_IsReadAsItsOwnParameter(string word, int number)
    {
        var text = $"This land enters tapped unless your opponents control {word} or more lands.";
        var family = new EntersTappedUnlessOpponentsLandsFamily();
        var reading = family.Read(Land(text), text)!;

        reading.Parameters.Should().Be(number.ToString(CultureInfo.InvariantCulture));
        family.TryRender(reading).Should().Be(text);
        family.Define(reading)!.Value.Single().Should().Be(new EntersTappedUnlessDef(new PermanentsControlled(CountedControl.YourOpponents, number, ObjectFilter.Is(CardType.Land))));
    }

    [Theory]
    [InlineData("This creature enters tapped unless your opponents control eight or more lands.")]
    [InlineData("This land enters tapped unless an opponent controls eight or more lands.")]
    [InlineData("This land enters tapped unless each opponent controls eight or more lands.")]
    [InlineData("This land enters tapped unless your opponents control eight or fewer lands.")]
    [InlineData("This land enters tapped unless your opponents control eight lands.")]
    [InlineData("This land enters tapped unless your opponents control one or more lands.")]
    [InlineData("This land enters tapped unless your opponents control 8 or more lands.")]
    [InlineData("This land enters tapped unless your opponents control eight or more basic lands.")]
    [InlineData("This land enters tapped unless your opponents control eight or more other lands.")]
    [InlineData("This land enters tapped unless you control eight or more lands.")]
    [InlineData("This land enters tapped unless your opponents control eight or more lands. You gain 1 life.")]
    [InlineData("You may have this land enter tapped unless your opponents control eight or more lands.")]
    public void OtherWordings_DoNotReadAsThisFamily(string text) =>
        new EntersTappedUnlessOpponentsLandsFamily().Read(Land(text), text).Should().BeNull();

    [Fact]
    public void OnlyAOneFacedLandWithTheLineAsItsOwnParagraph_IsRead()
    {
        const string text = "This land enters tapped unless your opponents control eight or more lands.";
        var family = new EntersTappedUnlessOpponentsLandsFamily();

        family.Read(Land(text), text).Should().NotBeNull();
        family.Read(null, text).Should().BeNull();
        family.Read(new CardEntity { Name = "Fixture Rock", TypeLine = "Artifact", OracleText = text }, text).Should().BeNull();
        family.Read(new CardEntity { Name = "Fixture // Land", TypeLine = "Land // Land", OracleText = text }, text).Should().BeNull();
        family.Read(Land("Choose one —\n• " + text + "\n• Draw a card."), text).Should().BeNull("a mode is scoped");
    }

    [Theory]
    [InlineData("another-family", "8", "land", null)]
    [InlineData("enters-tapped-unless-opponents-lands", "1", "land", null)]
    [InlineData("enters-tapped-unless-opponents-lands", "0", "land", null)]
    [InlineData("enters-tapped-unless-opponents-lands", "021", "land", null)]
    [InlineData("enters-tapped-unless-opponents-lands", "21", "land", null)]
    [InlineData("enters-tapped-unless-opponents-lands", "8", "artifact", null)]
    [InlineData("enters-tapped-unless-opponents-lands", "8", null, null)]
    [InlineData("enters-tapped-unless-opponents-lands", "8", "land", "you gain 1 life")]
    public void UnsupportedReadings_HaveNoDefinition(string family, string parameters, string? self, string? rest)
    {
        var reading = new LineReading(family, parameters, self, rest);
        var reader = new EntersTappedUnlessOpponentsLandsFamily();

        reader.TryRender(reading).Should().BeNull();
        reader.Define(reading).Should().BeNull();
    }

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_EveryPrintedNumber_ThroughTheDefinition(string number) =>
        ProofRunner.For(Proof()).Baseline(new LineReading("enters-tapped-unless-opponents-lands", number, "land"));

    [Theory]
    [InlineData("3")]
    [InlineData("4")]
    public Task AnotherNumber_PlaysByItsOwnNumber(string number) => Baseline_EveryPrintedNumber_ThroughTheDefinition(number);

    [Fact]
    public void ThePool_PrintsOneNumber() => Proof().PoolReadings.Select(row => row.Parameters).Should().Equal("8");

    [Fact]
    public void TheReadingAndItsMutants_AreAudited()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToList();
        Benchmark.Within(TimeSpan.FromSeconds(30), () => Task.Run(async () =>
        {
            FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
            (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
            (await FamilyAudit.Mutations([family])).Should().BeEmpty();
            (await FamilyAudit.LineRemovals([family])).Should().BeEmpty();
        }).GetAwaiter().GetResult(), elapsed => output.WriteLine($"audit in {elapsed.TotalMilliseconds:F0} ms"));
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_TheControllersOpponentsAreCounted() =>
        Proof().Sweep("", Variant.ControlChange, EntersTappedUnlessOpponentsLinesInAGameTests.Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_TheOpponentsLandsAreAddedUp() =>
        Proof().Sweep("", Variant.ThreeSeats, EntersTappedUnlessOpponentsLinesInAGameTests.Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_ATokenCopyIsJudgedAsItEnters() =>
        Proof().Sweep("", Variant.Copy, EntersTappedUnlessOpponentsLinesInAGameTests.Plays, output);

    /// <summary>CR 614.1, 616.1 — Thalia taps an opponent's nonbasic land whatever the land's own condition says.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task Replacement_AnotherEffectsTapStays(bool met)
    {
        using var game = new TestGame(carol: met ? new() : null);
        for (var i = 0; i < (met ? 8 : 0); i++) game.Place(game.Bob, "Forest");
        await game.EnterAsync(game.Bob, "Thalia, Heretic Cathar");

        var card = (Permanent)await game.EnterAsync(game.Alice, Card);

        card.IsTapped.Should().BeTrue();
    }
}

public sealed class EntersTappedUnlessOpponentsLandsProof : WholeLineProof<EntersTappedUnlessOpponentsLandsFamily>
{
    private static int Number(LineReading node) => int.Parse(node.Parameters, CultureInfo.InvariantCulture);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Fixture Land", TypeLine = "Land", OracleText = Family.TryRender(node),
    };

    // The board follows the printed number, not the reading played: a mutant is asked the same questions.
    public override void Arrange(LineReading node, Scene scene) => scene.Facts["number"] = Number(node);

    // One game: the opponent one land short with as many of your own, then the last land.
    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var number = (int)scene.Facts["number"]!;
        var game = scene.Game;
        for (var i = 0; i < number - 1; i++) game.Place(game.Bob, "Forest");
        for (var i = 0; i < number; i++) game.Place(scene.You, "Forest");
        scene.Facts["below"] = (await Enter(node, game, scene.You, omitLine)).IsTapped;
        game.Place(game.Bob, "Forest");
        scene.Facts["at"] = (await Enter(node, game, scene.You, omitLine)).IsTapped;
    }

    private async Task<Permanent> Enter(LineReading node, TestGame game, Majik.Core.Players.Player you, bool omitLine)
    {
        var definition = CardDefinition.Land("Fixture Land");
        if (!omitLine) definition.WithAbility(Family.Ability(node));
        return (Permanent)await game.EnterAsync(you, (Card)DefinitionBuild.Build(definition.Build(), you));
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        scene.Facts["below"].Should().Be(true, "one short of the number");
        scene.Facts["at"].Should().Be(false, "the number is met");
        after[0].Life.Should().Be(before[0].Life);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
    [
        node with { Parameters = (Number(node) + 1).ToString(CultureInfo.InvariantCulture) },
        node with { Parameters = (Number(node) - 1).ToString(CultureInfo.InvariantCulture) },
    ];
}
