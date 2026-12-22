using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class RandomOpponentAttackInAGameTests
{
    private const string Ruhan = "Ruhan of the Fomori";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = RandomOpponentAttackPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EachReadingMakesItsSourceAttackAChosenOpponent(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task EachChangeToItsWordsIsRefusedByTheGame()
    {
        var family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);
        var proof = new TriggeredLineProof();
        var runner = ProofRunner.For(proof);
        var original = Assert.Single(family.LinesOf(Ruhan), line => proof.PartitionOf(line.Reading) == Partition).Reading;
        var own = TriggeredPartitionGame.For(Partition)!.Mutations(original.Parameters[(Partition.Length + 1)..])
            .Select(line => original with { Parameters = Partition + ";" + line }).ToArray();
        own.Should().HaveCount(3).And.NotContain(original);
        foreach (var change in own)
            (await runner.Kills(original, change)).Should().BeTrue(change.Parameters);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDeckBuiltRuhanIsAcceptedAndAttacksInCommander(int seats)
    {
        CardPlayability.RefusedIn([Ruhan], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Ruhan, .. Enumerable.Repeat("Island", 98)], Commanders: ["Dragonlord Atarka"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var card = (Creature)you.Zones.Library.CardsView.Single(card => card.Name == Ruhan);
        game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Battlefield);

        await BeginCombat(game, you);

        Chosen(game, you, card);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheControllerWhenItTriggeredChoosesAmongTheirOwnOpponents()
    {
        var reached = new HashSet<string>();
        for (var seed = 1; seed <= 16; seed++)
        {
            using var game = new TestGame(carol: new(), seed: seed);
            var source = (Creature)game.Place(game.Alice, Ruhan);
            source.ChangeController(game.Carol);
            await BeginCombat(game, game.Carol, resolve: false);
            var firing = Stacked(game, game.Carol, source);
            Assert.Same(game.Carol, firing.ControllerWhenTriggered);
            source.ChangeController(game.Bob);

            await game.ResolveAsync();

            reached.Add(Assert.Single(Named(game, source)).Name);
        }

        // Carol's opponents are Alice and Bob: the player who took the creature afterwards is still one of them.
        Assert.Equal(["Alice", "Bob"], reached.Order());
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ATriggerWhoseSourceLeftRequiresNothingOfAnyObject()
    {
        using var game = new TestGame(carol: new());
        var source = (Creature)game.Place(game.Alice, Ruhan);
        await BeginCombat(game, game.Alice, resolve: false);
        Stacked(game, game.Alice, source);
        game.Leave(source, ZoneType.Exile);
        game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield);

        await game.ResolveAsync();

        Assert.False(game.Services.Effects.HasDirectedAttack(source));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AReplacementThatDivertsTheEntryLeavesNothingToTrigger()
    {
        using var game = new TestGame(carol: new());
        var source = (Creature)game.Place(game.Alice, Ruhan, ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == source && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        await game.EnterAsync(game.Alice, source);

        await BeginCombat(game, game.Alice, resolve: false);

        Assert.True(game.Services.Stack.IsEmpty);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyChoosesForItself()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var original = (Creature)game.Place(game.Alice, Ruhan);
        var copy = (Creature)Assert.Single(TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones));

        await BeginCombat(game, game.Carol);

        Chosen(game, game.Carol, copy);
        Assert.Empty(Named(game, original));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForksChooseFromTheirOwnSourceAndLeaveTheLiveDrawAlone(bool stacked)
    {
        async Task<string> Play(bool forks)
        {
            using var live = new TestGame(carol: new(), dave: new(), seed: 11);
            var you = live.Players[0];
            var source = (Creature)live.Place(you, Ruhan);
            await BeginCombat(live, you, resolve: false);
            if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(you);
            if (forks)
            {
                var first = Fork(live.Game);
                var child = Fork(first.Game);
                var mine = (Permanent)child.State.CardMap[source.InstanceId];
                using (child.UncheckedDriver.Open())
                {
                    if (!stacked) child.Game.Services.Triggers.PutPendingTriggersOnStack(child.Game.Players[0]);
                    await child.UncheckedDriver.PriorityRoundAsync();
                    Assert.Single(child.Game.Players, player => child.Game.Services.Effects.DirectedAttacksObeyed(mine, player) > 0);
                }
                Assert.False(live.Services.Effects.HasDirectedAttack(source));
            }

            if (!stacked) live.Services.Triggers.PutPendingTriggersOnStack(you);
            await live.ResolveAsync();
            return Chosen(live, you, source).Name;
        }

        Assert.Equal(await Play(forks: false), await Play(forks: true));
    }

    [Fact]
    public async Task AReplayRepeatsTheChoiceBeforeAndAfterItResolves()
    {
        const int seed = 880413;
        using var liveIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        var before = Save(live);
        while (!live.LiveStack.IsEmpty)
            prompt = await Answer(live, prompts, prompt, new PassPriorityCommand());
        var chosen = LiveChoice(live);
        var after = Save(live);
        var expected = Fingerprint(live);

        foreach (var (snapshot, unresolved) in new[] { (before, true), (after, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            if (unresolved)
                while (!replay.LiveStack.IsEmpty)
                    restored = await Answer(replay, replayPrompts, restored, new PassPriorityCommand());
            Assert.Equal(chosen, LiveChoice(replay));
            Assert.Equal(expected, Fingerprint(replay));
        }
    }

    private static GameFacade Position() =>
        LiveTable.Create(new Seat(Battlefield: [Ruhan]), new Seat(), new Seat(), new Seat()).Facade;

    private static string LiveChoice(GameFacade facade)
    {
        var source = Assert.Single(facade.Alice.Zones.Battlefield.CardsView.OfType<Creature>(), card => card.Name == Ruhan);
        return Assert.Single(facade.Seats,
            seat => facade.Game.Services.Effects.DirectedAttacksObeyed(source, seat) == 1).Name;
    }

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);

    private static GameSnapshot Save(GameFacade facade) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }

    private static async Task BeginCombat(TestGame game, Player active, bool resolve = true)
    {
        game.SetTurn(active);
        if (resolve)
        {
            await game.BeginStepAsync(StepStateType.BeginningOfCombat);
            return;
        }

        game.Services.EventBus.Publish(new Majik.Core.Events.StepStartedEvent(StepStateType.BeginningOfCombat, active));
    }

    private static TriggeredAbility Stacked(TestGame game, Player player, Permanent source)
    {
        game.Services.Triggers.PutPendingTriggersOnStack(player);
        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(source, firing.Source);
        return firing;
    }

    private static List<Player> Named(TestGame game, Permanent source) => game.Players
        .Where(player => game.Services.Effects.DirectedAttacksObeyed(source, player) > 0).ToList();

    /// <summary>The one opponent the source is required to attack, and that the attack declaration agrees.</summary>
    private static Player Chosen(TestGame game, Player you, Permanent source)
    {
        var chosen = Assert.Single(Named(game, source));
        Assert.NotSame(you, chosen);
        var request = new AttackRequest(you, [source], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        Assert.Same(source, Assert.Single(request.MustAttack));
        Assert.Same(chosen, Assert.Single(request.Repair(CombatPlan.None).Attackers).DefendingPlayerOrPlaneswalker);
        return chosen;
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(724),
        _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private sealed class RandomOpponentAttackGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override async Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Attack witness", "", 2, 2);
            if (frame is not null) definition.WithAbility(frame);
            var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
            await BeginCombat(game, game.Alice);
            Chosen(game, game.Alice, source);
        }

        internal override async Task PlayCard(TestGame game, Table table, string card)
        {
            var source = table.Put(card);
            await BeginCombat(game, table.You);
            Chosen(game, table.You, source);
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("combat on your turn", "your upkeep", StringComparison.Ordinal);
            yield return line.Replace("an opponent", "a player", StringComparison.Ordinal);
            yield return line.Replace("this combat", "this turn", StringComparison.Ordinal);
        }
    }
}
