using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the "at the beginning of your end step, create a token" partition of the triggered family
/// (CR 513.1, 111.1, 603.3a).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class YourEndStepTokenInAGameTests
{
    private const string Badger = "Brightcap Badger // Fungus Frolic";
    private const string TriggerFamily = "line." + TriggeredLineFamily.FamilyName;
    private const string EndStep = YourEndStepTokenPartition.Name;
    private const string EndStepHead = "At the beginning of your end step";
    private const string EachPlayerPlant = "each player creates a 1/1 green Plant creature token";

    public static TheoryData<LineReading> EndStepReadings() => TriggeredPartitionGame.Readings(EndStep);

    [Theory]
    [MemberData(nameof(EndStepReadings))]
    [ProvesFamily(TriggerFamily, Scenario.Baseline, Partition = EndStep)]
    public Task EveryReadingCreatesItsOneToken(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [InlineData("At the beginning of your end step, create a 1/1 green Saproling creature token.", EndStep)]
    [InlineData("At the beginning of your end step, create two 1/1 green Saproling creature tokens.", WatchedEventPartition.Name)]
    [InlineData("At the beginning of your end step, create a 1/1 white Bird creature token with flying.", WatchedEventPartition.Name)]
    [InlineData("At the beginning of your end step, create a 1/1 colorless Golem creature token.", WatchedEventPartition.Name)]
    [InlineData(EndStepHead + ", " + EachPlayerPlant + ".", WatchedEventPartition.Name)]
    public void OnlyOneColouredTokenWithNoAbilitiesStaysOfThisPartition(string line, string partition)
    {
        var card = new CardData.CardEntity { Name = "Source", TypeLine = "Enchantment", OracleText = line };

        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).Read(card, line)!.Parameters
            .Should().StartWith(partition + ";");
    }

    [Theory] // CR 101.4, 111.2, 614.16: the replacement applies only to the player creating that token.
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachPlayersTokenEntersInOneBatchInTurnOrder(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var frame = TriggerProductGame.Frame(EndStepHead, EachPlayerPlant);
        Assert.True(TriggerProductGame.Allowed(frame));
        var source = CardDefinition.Enchantment("End step witness", "").WithAbility(frame).Build();
        game.Place(game.Bob, DefinitionBuild.Build(source, game.Bob));
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var batches = game.Record<CardsMovedTogetherEvent>();

        await BeginEndStep(game, game.Alice);
        Assert.Empty(batches);
        await BeginEndStep(game, game.Bob);

        var inTurnOrder = game.Players.Skip(1).Concat([game.Alice, game.Alice]);
        var tokens = Assert.Single(batches).Moves.Moves.Select(move =>
        {
            Assert.Equal(ZoneType.Battlefield, move.ToZone);
            return Assert.IsAssignableFrom<Creature>(move.Card);
        }).ToArray();
        Assert.Equal(inTurnOrder, tokens.Select(token => token.Controller));
        foreach (var (token, seat) in tokens.Zip(inTurnOrder))
        {
            Assert.True(token.IsToken);
            Assert.Same(seat, token.Owner);
            Assert.Contains(token, seat.Zones.Battlefield.CardsView);
            Assert.Equal((1, 1), token.PrintedPowerToughness);
            Assert.Equal(ManaColor.Green, Assert.Single(token.GetEffectiveColors()));
            Assert.Contains(CardSubtype.Plant, token.GetEffectiveSubtypes());
        }
    }

    [Fact]
    public async Task TheProofRejectsMutationsToTheStepAndTheToken()
    {
        var reading = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(Badger)
            .Single(line => line.Reading.Parameters.StartsWith(EndStep + ";", StringComparison.Ordinal)).Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        var game = TriggeredPartitionGame.For(EndStep)!;
        foreach (var line in game.Mutations(reading.Parameters[(EndStep.Length + 1)..]))
            (await runner.Kills(reading, reading with { Parameters = EndStep + ";" + line })).Should().BeTrue(line);
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.ThreeSeats, Partition = EndStep)]
    [ProvesFamily(TriggerFamily, Scenario.Copy, Partition = EndStep)]
    public async Task ATokenCopyFiresOnlyInItsOwnControllersEndStepAtThreeSeats()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, Badger);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones));

        await BeginEndStep(game, game.Bob);
        Saprolings(game.Alice).Should().BeEmpty();
        Saprolings(game.Bob).Should().BeEmpty();
        Saprolings(game.Carol).Should().BeEmpty();

        await BeginEndStep(game, game.Carol);
        Saprolings(game.Carol).Should().ContainSingle();
        Saprolings(game.Alice).Should().BeEmpty();
        copy.Zone.Should().Be(ZoneType.Battlefield);

        await BeginEndStep(game, game.Alice);
        Saprolings(game.Alice).Should().ContainSingle();
        Saprolings(game.Carol).Should().ContainSingle();
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.ControlChange, Partition = EndStep)]
    [ProvesFamily(TriggerFamily, Scenario.LastKnownInformation, Partition = EndStep)]
    public async Task TheControllerWhenItTriggeredGetsTheToken_ThoughTheSourceChangesHandsAndLeaves()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Badger);
        source.ChangeController(game.Bob);
        var expected = source.Ref;
        game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(expected, firing.SourceObject);
            Assert.Same(game.Bob, firing.ControllerWhenTriggered);
            source.ChangeController(game.Carol);
            game.Leave(source, ZoneType.Exile);
            return PriorityAction.Pass;
        });

        await BeginEndStep(game, game.Bob);

        Saprolings(game.Bob).Should().ContainSingle();
        Saprolings(game.Alice).Should().BeEmpty();
        Saprolings(game.Carol).Should().BeEmpty();
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Replacement, Partition = EndStep)]
    public async Task ATokenReplacementDoublesTheOneToken()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Badger);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");

        await BeginEndStep(game, game.Alice);

        Saprolings(game.Alice).Should().HaveCount(2);
    }

    private static async Task BeginEndStep(TestGame game, Player active)
    {
        game.SetTurn(active, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
    }

    private static IEnumerable<Permanent> Saprolings(Player player) => player.Zones.Battlefield.CardsView.OfType<Permanent>()
        .Where(card => card.IsToken && card.GetEffectiveSubtypes().Contains(CardSubtype.Saproling));

    private sealed partial class EndStepTokenGame : TriggeredPartitionGame
    {
        [GeneratedRegex(@"create a (?<p>\d+)/(?<t>\d+) (?<colour>\w+) (?<type>\w+) creature token\.$")]
        private static partial Regex Token();

        internal override string Id => EndStep;

        // What happens is what the printed words say; only the ability is the played one's.
        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Enchantment("End step witness", "");
            if (frame is not null) definition.WithAbility(frame);
            game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
            return Verify(game, game.Alice, game.Bob, printed.Parameters);
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            table.Put(card);
            var reading = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card)
                .Single(line => line.Reading.Parameters.StartsWith(EndStep + ";", StringComparison.Ordinal)).Reading;
            return Verify(game, table.You, table.Foe, reading.Parameters);
        }

        private static async Task Verify(TestGame game, Player you, Player opponent, string printed)
        {
            var words = Token().Match(printed);
            words.Success.Should().BeTrue(printed);
            var subtype = Enum.Parse<CardSubtype>(words.Groups["type"].Value);
            var colour = Enum.Parse<ManaColor>(words.Groups["colour"].Value, ignoreCase: true);

            var alreadyThere = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).ToHashSet();
            await BeginEndStep(game, opponent);
            Made(you).Should().BeEmpty("another player's end step is not yours");
            await BeginEndStep(game, you);

            var token = Made(you).Should().ContainSingle().Subject;
            (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be(
                (int.Parse(words.Groups["p"].Value), int.Parse(words.Groups["t"].Value)));
            token.GetEffectiveSubtypes().Should().Contain(subtype);
            token.GetEffectiveColors().Should().Equal(colour);
            Made(opponent).Should().BeEmpty();

            IEnumerable<Permanent> Made(Player player) => player.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => card.IsToken && !alreadyThere.Contains(card));
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("your end step", "your upkeep", StringComparison.Ordinal);
            yield return line.Replace("your end step", "each end step", StringComparison.Ordinal);
            yield return line.Replace("create a", "create two", StringComparison.Ordinal)
                .Replace(" token.", " tokens.", StringComparison.Ordinal);
            // Each of these differs from the line whatever token it prints.
            var words = Token().Match(line);
            yield return Changed("p", words.Groups["p"].Value == "2" ? "3" : "2");
            yield return Changed("t", words.Groups["t"].Value == "2" ? "3" : "2");
            yield return Changed("colour", words.Groups["colour"].Value == "red" ? "white" : "red");
            yield return Changed("type", words.Groups["type"].Value == "Elf" ? "Goblin" : "Elf");

            string Changed(string group, string value) =>
                line[..words.Groups[group].Index] + value + line[(words.Groups[group].Index + words.Groups[group].Length)..];
        }
    }
}
