using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class KeigaDeathControlInAGameTests(ITestOutputHelper output)
{
    private const string Keiga = "Keiga, the Tide Star";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = DeathGainControlPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task ThePrintedReadingTakesTheChosenCreature(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutation in runner.Mutations(reading).Cast<LineReading>())
            Assert.True(await runner.Kills(reading, mutation), mutation.Parameters);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task ThePermanentCopyHasItsOwnDeathAndOwnController() =>
        new TriggeredLineProof().Sweep(Partition, Variant.Copy, TriggeredLineProofTests.Plays, output);

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheLastControllerKeepsThePrizeThroughCleanupAndACompetingTemporaryGrant()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Keiga);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        var original = source.Ref;
        game.Script(game.Carol).QueueTargets([target]);

        game.Leave(source, ZoneType.Graveyard);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Equal(original, firing.SourceObject);
        Assert.Same(game.Carol, firing.Controller);
        Assert.Contains(source, game.Alice.Zones.Graveyard.CardsView);
        game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
        Assert.NotEqual(original, source.Ref);

        await game.ResolveAsync();
        Assert.Same(game.Carol, target.Controller);
        Assert.Same(game.Bob, target.Owner);
        Assert.Same(game.Alice, source.Controller);
        await game.RunTurnAsync(game.Carol);
        Assert.Same(game.Carol, target.Controller);

        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(target, game.Bob));
        Assert.Same(game.Bob, target.Controller);
        await game.RunTurnAsync(game.Bob, 3);
        Assert.Same(game.Carol, target.Controller);

        var stolen = target.Ref;
        game.Leave(target, ZoneType.Exile);
        game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        Assert.NotEqual(stolen, target.Ref);
        Assert.Same(game.Bob, target.Controller);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AnExileReplacementPreventsTheDeathAndTheControlGrant()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, Keiga);
        var target = game.Place(game.Bob, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, source) && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        Assert.Same(game.Bob, target.Controller);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSoleTargetIsRecheckedForItsObjectAndEffectiveType(bool blink)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, Keiga);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var replacement = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueTargets([target]);
        game.Leave(source, ZoneType.Graveyard);
        await Announce(game, game.Alice);
        Assert.Same(target, Assert.Single(Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).ChosenTargets[0]));

        if (blink)
        {
            var old = target.Ref;
            game.Leave(target, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            Assert.NotEqual(old, target.Ref);
        }
        else
        {
            game.Services.Effects.Register(TypeEffects.NotACreature(target));
            Assert.False(target.IsEffectivelyCreature());
        }

        await game.ResolveAsync();
        Assert.Same(game.Bob, target.Controller);
        Assert.Same(game.Bob, replacement.Controller);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Fact]
    public async Task ADeathWithNoLegalTargetsHasNoStackEntry()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, Keiga);
        var artifact = game.Place(game.Bob, "Darksteel Relic");
        var targets = game.Record<TargetsChosenEvent>();

        game.Leave(source, ZoneType.Graveyard);
        await Announce(game, game.Alice);
        Assert.Empty(targets);
        Assert.True(game.Services.Stack.IsEmpty);
        Assert.Same(game.Bob, artifact.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStrictCommanderGameCastsKeigaAndTakesTheChosenCreature(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Keiga], EmbeddedCardRepository.Shared, seats));
        var deck = new TestSeat(Deck: [Keiga, "Island", "Forest", "Mountain"], Commanders: ["Miirym, Sentinel Wyrm"]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null,
            dave: seats == 4 ? deck : null, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var foe = game.Alice;
        var source = you.Zones.Library.CardsView.Single(card => card.Name == Keiga);
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "5U");
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();

        var permanent = Assert.IsAssignableFrom<Permanent>(source);
        Assert.True(permanent.HasEffectiveKeyword("Flying"));
        Assert.Single(permanent.Abilities.OfType<TriggeredAbility>());
        await Verify(game, you, foe, permanent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitingAndStackedFiringsRebindInNestedForks(bool stacked)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = game.Place(game.Alice, Keiga);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain((Permanent)source, game.Carol));
        var oldSource = source.Ref;
        game.Leave(source, ZoneType.Graveyard);
        if (stacked)
        {
            game.Script(game.Carol).QueueTargets([target]);
            await Announce(game, game.Carol);
        }

        var parent = Fork(game.Game);
        var child = Fork(parent.Game.Game);
        foreach (var (gameCopy, script) in new[] { child, parent })
        {
            Assert.True(gameCopy.State.IsComplete);
            var controller = gameCopy.Game.Players.Single(player => player.Id == game.Carol.Id);
            var opponent = gameCopy.Game.Players.Single(player => player.Id == game.Bob.Id);
            var clone = opponent.Zones.Battlefield.CardsView.Single(card => card.InstanceId == target.InstanceId);
            var firing = Assert.IsType<TriggeredAbility>(stacked ? gameCopy.Game.Services.Stack.Top
                : Assert.Single(gameCopy.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Equal(oldSource, firing.SourceObject);
            Assert.Same(controller, firing.Controller);
            if (!stacked) script.QueueTargets([clone]);

            using (gameCopy.UncheckedDriver.Open()) await gameCopy.UncheckedDriver.PriorityRoundAsync();
            Assert.Same(controller, clone.Controller);
            Assert.Same(game.Bob, target.Controller);
        }

        if (!stacked) game.Script(game.Carol).QueueTargets([target]);
        await game.ResolveAsync();
        Assert.Same(game.Carol, target.Controller);

        (SandboxGame Game, ScriptedAgent Agent) Fork(Majik.Core.Game.Game from)
        {
            ScriptedAgent? agent = null;
            var copy = SandboxGame.From(from.Players, new GameRandom(7), player =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                if (player.Id == game.Carol.Id) agent = script;
                return script;
            }, from.Services.Stack, from.Services.TurnState, EmbeddedCardRepository.Shared);
            return (copy, agent!);
        }
    }

    private static async Task Announce(TestGame game, Player active)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(active,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(active));
    }

    private static async Task Verify(TestGame game, Player you, Player foe, Permanent source)
    {
        var target = (Permanent)game.Place(foe, "Grizzly Bears");
        var other = (Permanent)game.Place(foe, "Hill Giant");
        var artifact = game.Place(foe, "Darksteel Relic");
        var choices = game.Record<TargetsChosenEvent>();
        game.Script(you).QueueTargets([target]);
        game.Leave(source, ZoneType.Graveyard);
        Assert.Same(foe, target.Controller);

        await game.ResolveAsync();
        target.Controller.Should().BeSameAs(you);
        Assert.Same(foe, target.Owner);
        Assert.Same(foe, other.Controller);
        Assert.Same(foe, artifact.Controller);
        var announced = Assert.Single(choices);
        Assert.Same(you, announced.TargetingController);
        Assert.Same(target, Assert.IsType<Target>(Assert.Single(announced.Targets)).TargetObject);
    }

    private sealed class PartitionGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Control fixture", "", 3, 3);
            if (frame is not null) definition.WithAbility(frame);
            var source = (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice);
            return Verify(game, game.Alice, game.Bob, game.Place(game.Alice, source));
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            Verify(game, table.You, table.Foe, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("~ dies", "~ enters", StringComparison.Ordinal);
            yield return line.Replace("target creature", "target artifact", StringComparison.Ordinal);
            yield return line.Replace("target creature", "up to one target creature", StringComparison.Ordinal);
            yield return line.Replace("creature.", "creature until end of turn.", StringComparison.Ordinal);
        }
    }
}
