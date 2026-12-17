using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The six scenarios of "This land enters tapped unless a player has N or less life." (CR 614.1d,
/// 614.12).</summary>
[Trait("Category", "Guard")]
public sealed class EntersTappedUnlessPlayerLifeProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.enters-tapped-unless-a-player-life";
    private const string Campground = "Abandoned Campground";

    private static EntersTappedUnlessPlayerLifeProof Proof() => new();

    private static CardEntity Land(string text) => new() { Name = "Fixture Campground", TypeLine = "Land", OracleText = text };

    [Fact]
    public void EveryPrintingOfTheLine_ReadsRoundTripsAndCites()
    {
        var family = FamilyRegistry.Reader<EntersTappedUnlessPlayerLifeFamily>();
        var lines = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.RecordText)))
            .Where(l => Regex.IsMatch(l.RecordText, @" enters tapped unless a player has [0-9]+ or less life\.$")).ToList();
        lines.Should().HaveCount(10);

        foreach (var (card, text) in lines)
        {
            var reading = Assert.IsType<LineReading>(family.Read(card, text));
            (reading.Parameters, reading.Self, reading.Rest).Should().Be(("13", "land", null));
            family.TryRender(reading).Should().Be(text);
            family.Uncite(family.Cite(reading), card).Should().Be(reading);
        }
    }

    [Theory]
    [InlineData("2")]
    [InlineData("12")]
    public void AnotherNumber_IsReadAsItsOwnParameter(string number)
    {
        var text = $"This land enters tapped unless a player has {number} or less life.";
        var family = new EntersTappedUnlessPlayerLifeFamily();
        var reading = family.Read(Land(text), text)!;

        reading.Parameters.Should().Be(number);
        family.Define(reading).Should().NotBeNull();
        family.Define(reading)!.Value.Single().Should().Be(new EntersTappedUnlessPlayerLifeDef(int.Parse(number, CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("This creature enters tapped unless a player has 13 or less life.")]
    [InlineData("This land enters tapped unless you have 13 or less life.")]
    [InlineData("This land enters tapped unless each player has 13 or less life.")]
    [InlineData("This land enters tapped unless an opponent has 13 or less life.")]
    [InlineData("This land enters tapped unless a player has fewer than 13 life.")]
    [InlineData("This land enters tapped unless a player has 13 or more life.")]
    [InlineData("You may have this land enter tapped unless a player has 13 or less life.")]
    [InlineData("This land enters tapped unless a player has 13 or less life. You gain 1 life.")]
    [InlineData("This land enters tapped unless a player has 0 or less life.")]
    [InlineData("This land enters tapped unless a player has 013 or less life.")]
    [InlineData("This land enters tapped unless a player has -1 or less life.")]
    [InlineData("This land enters tapped unless a player has 99999999999 or less life.")]
    [InlineData("This land enters tapped unless a player has thirteen or less life.")]
    public void OtherWordings_DoNotReadAsThisFamily(string text) =>
        new EntersTappedUnlessPlayerLifeFamily().Read(Land(text), text).Should().BeNull();

    [Fact]
    public void OnlyAOneFacedLandWithTheLineAsItsOwnParagraph_IsRead()
    {
        const string text = "This land enters tapped unless a player has 13 or less life.";
        var family = new EntersTappedUnlessPlayerLifeFamily();

        family.Read(Land(text), text).Should().NotBeNull();
        family.Read(null, text).Should().BeNull();
        family.Read(new CardEntity { Name = "Fixture Rock", TypeLine = "Artifact", OracleText = text }, text).Should().BeNull();
        family.Read(new CardEntity { Name = "Fixture // Land", TypeLine = "Land // Land", OracleText = text }, text).Should().BeNull();
        family.Read(Land("Choose one —\n• " + text + "\n• Draw a card."), text).Should().BeNull("a mode is scoped");
    }

    [Theory]
    [InlineData("another-family", "13", "land", null)]
    [InlineData("enters-tapped-unless-a-player-life", "0", "land", null)]
    [InlineData("enters-tapped-unless-a-player-life", "013", "land", null)]
    [InlineData("enters-tapped-unless-a-player-life", "13", "artifact", null)]
    [InlineData("enters-tapped-unless-a-player-life", "13", null, null)]
    [InlineData("enters-tapped-unless-a-player-life", "13", "land", "you gain 1 life")]
    public void UnsupportedReadings_HaveNoDefinition(string family, string parameters, string? self, string? rest)
    {
        var reading = new LineReading(family, parameters, self, rest);
        var reader = new EntersTappedUnlessPlayerLifeFamily();

        reader.TryRender(reading).Should().BeNull();
        if (family == reader.Name) reader.Define(reading).Should().BeNull();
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
        ProofRunner.For(Proof()).Baseline(new LineReading("enters-tapped-unless-a-player-life", number, "land"));

    [Theory]
    [InlineData("2")]
    [InlineData("12")]
    public Task AnotherNumber_PlaysByItsOwnNumber(string number) => Baseline_EveryPrintedNumber_ThroughTheDefinition(number);

    [Fact]
    public void ThePool_PrintsOneNumber() => Proof().PoolReadings.Select(row => row.Parameters).Should().Equal("13");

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
    public Task ControlChange_TheControllerNeedNotOwnTheLand() =>
        Proof().Sweep("", Variant.ControlChange, EntersTappedUnlessPlayerLifeLinesInAGameTests.Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_AnyOneSeatLiftsTheTap() =>
        Proof().Sweep("", Variant.ThreeSeats, EntersTappedUnlessPlayerLifeLinesInAGameTests.Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_ATokenCopyIsJudgedAsItEnters() =>
        Proof().Sweep("", Variant.Copy, EntersTappedUnlessPlayerLifeLinesInAGameTests.Plays, output);

    /// <summary>CR 614.1, 616.1 — Thalia taps an opponent's nonbasic land whatever the land's own condition says, and
    /// the land's condition taps it whatever Spelunking's controller would have.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(13)]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task Replacement_AnotherEffectsTapStays(int life)
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, "Thalia, Heretic Cathar");
        game.Bob.LoseLife(20 - life);

        var card = (Permanent)await game.EnterAsync(game.Alice, Campground);

        card.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 400.7 — the card that left and came back is judged again, by the life totals then.</summary>
    [Fact]
    public async Task TheReturnedCard_IsANewPermanent_JudgedAgain()
    {
        using var game = new TestGame();
        var card = (Permanent)await game.EnterAsync(game.Alice, Campground);
        var first = card.Ref;
        card.IsTapped.Should().BeTrue();
        game.Bob.LoseLife(7);

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }

        card.Ref.Should().NotBe(first);
        card.IsTapped.Should().BeFalse();
    }

    /// <summary>A game saved with the land in hand, and a copy of it, play it to the same position.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlayingIt_SurvivesSaveAndReplay(bool qualifies)
    {
        const int seed = 591;
        GameFacade Position()
        {
            var facade = LiveTable.Create(new Seat(Hand: [Campground]), new Seat()).Facade;
            if (qualifies) facade.Bob.LoseLife(7);
            return facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var card = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == Campground);
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            var played = false;
            while (!played)
            {
                GameCommand command = prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.PlayableLandIds.Contains(card.InstanceId) == true
                    ? new PlayLandCommand(card.InstanceId)
                    : SnapshotReplayTests.NextCommand(live, prompt);
                played = command is PlayLandCommand { } land && land.LandInstanceId == card.InstanceId;
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }

            ((Permanent)card).IsTapped.Should().Be(!qualifies);
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);

            replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == Campground)
                .IsTapped.Should().Be(!qualifies);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
                .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }
}

public sealed class EntersTappedUnlessPlayerLifeProof : WholeLineProof<EntersTappedUnlessPlayerLifeFamily>
{
    private static int Number(LineReading node) => int.Parse(node.Parameters, CultureInfo.InvariantCulture);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Fixture Campground", TypeLine = "Land", OracleText = Family.TryRender(node),
    };

    // The life totals follow the printed number, not the reading played: a mutant is asked the same questions.
    public override void Arrange(LineReading node, Scene scene) => scene.Facts["number"] = Number(node);

    // Two entries: one with the other player one above the number, one with them at it. Both sides of the number
    // are asked, so the number moved by one either way fails.
    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var other = scene.Game.Bob;
        other.LoseLife(other.LifeTotal - ((int)scene.Facts["number"]! + 1));
        scene.Facts["above"] = (await Enter(node, scene, omitLine)).IsTapped;
        other.LoseLife(1);
        scene.Facts["at"] = (await Enter(node, scene, omitLine)).IsTapped;
        other.GainLife(scene.You.LifeTotal - other.LifeTotal);
    }

    private static async Task<Permanent> Enter(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Land("Fixture Campground");
        if (!omitLine) definition.WithAbility(EntersTappedUnlessPlayerLifeFamily.Ability(node));
        return (Permanent)await scene.Game.EnterAsync(scene.You, (Card)DefinitionBuild.Build(definition.Build(), scene.You));
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        scene.Facts["above"].Should().Be(true, "every player has more than the number");
        scene.Facts["at"].Should().Be(false, "one player is at the number");
        after[0].Life.Should().Be(before[0].Life);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
    [
        node with { Parameters = (Number(node) + 1).ToString(CultureInfo.InvariantCulture) },
        node with { Parameters = (Number(node) - 1).ToString(CultureInfo.InvariantCulture) },
    ];
}
