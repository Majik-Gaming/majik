using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class QuotedGrantLifecycleTests(ITestOutputHelper output)
{
    [Fact]
    public async Task AGrantedUpkeepChoiceSurvivesSaveAndCanBeAnsweredEitherWay()
    {
        const int seed = 3119;
        const string name = "Grizzly Bears";
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var choice = await Next(prompts);
        while (choice.YesNoView is null)
            choice = await Answer(live, prompts, choice, SnapshotReplayTests.NextCommand(live, choice));
        Assert.Contains(name, choice.YesNoView.Question, StringComparison.Ordinal);
        Assert.Equal(live.Alice.Id, choice.PlayerId);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var expected = await Finish(live, prompts, choice, pay: false);
        foreach (var pay in new[] { false, true })
        {
            var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => restoredPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var restored = await Next(restoredPrompts);
            while (restoredPrompts.Reader.TryRead(out var later)) restored = later;
            Assert.Equal(choice.YesNoView.Question, restored.YesNoView?.Question);
            var actual = await Finish(replay, restoredPrompts, restored, pay);
            if (!pay) Assert.Equal(expected, actual);
        }

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Battlefield: [name, "Forest"]),
                new Seat(Battlefield: ["Pendrell Mists"]), new Seat(), new Seat()).Facade;
        }

        static async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, bool pay)
        {
            prompt = await Answer(game, queue, prompt, new ChooseYesNoCommand(pay));
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                prompt = await Answer(game, queue, prompt, new ChooseManaCommand([]));
            while (!game.LiveStack.IsEmpty)
                prompt = await Answer(game, queue, prompt, new PassPriorityCommand());

            Assert.Equal(pay, game.Alice.Zones.Battlefield.CardsView.Any(card => card.Name == name));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopiesAndPhasingChangeTheCountAndSimultaneousDeathsLookBack(int seats)
    {
        using var seatFloor = Table.SeatAtLeast(seats);
        using var game = Table.New(commanders: QuotedLiveGrantGames.Commanders());
        var you = game.Alice;
        var commander = (Permanent)game.Place(you, Assert.Single(game.CommandersOf(you)));
        var first = (Permanent)game.Place(you, "Agent of the Iron Throne");
        var second = Majik.Core.Tokens.TokenFactory.CreateCopies(first, you, 1, game.Services.Zones).Single();
        var proxy = Majik.Core.Tokens.TokenFactory.CreateCopies(commander, game.Bob, 1, game.Services.Zones).Single();

        Assert.Equal(2, commander.Abilities.OfType<ITriggeredAbility>().Count());
        Assert.Empty(proxy.Abilities.OfType<ITriggeredAbility>());
        using (game.Game.EnterScope()) PhaseGroups.Apply([first], []);
        Assert.Single(commander.Abilities.OfType<ITriggeredAbility>());
        using (game.Game.EnterScope()) PhaseGroups.Apply([], [first]);
        Assert.Equal(2, commander.Abilities.OfType<ITriggeredAbility>().Count());

        // CR 603.10a. The commander and the artifact both die in the same event as both granters.
        var artifact = game.Place(you, "Darksteel Ingot");
        game.Script(you).QueueYesNo(false);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(first, ZoneType.Graveyard), new(second, ZoneType.Graveyard),
                new(commander, ZoneType.Graveyard), new(artifact, ZoneType.Graveyard)]);
        await game.ResolveAsync();
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(36, opponent.LifeTotal));
    }

    [Fact]
    public void LaterAbilityRemovalWinsUntilAnEvenLaterGrant()
    {
        using var game = Table.New(commanders: QuotedLiveGrantGames.Commanders());
        var commander = (Permanent)game.Place(game.Alice, Assert.Single(game.CommandersOf(game.Alice)));
        game.Place(game.Alice, "Agent of the Iron Throne");
        Assert.Single(commander.Abilities.OfType<ITriggeredAbility>());
        var removal = game.Place(game.Bob, "Dress Down");
        Assert.Empty(commander.Abilities.OfType<ITriggeredAbility>());
        game.Place(game.Alice, "Agent of the Iron Throne");
        Assert.Single(commander.Abilities.OfType<ITriggeredAbility>());
        game.Leave(removal, ZoneType.Graveyard);
        Assert.Equal(2, commander.Abilities.OfType<ITriggeredAbility>().Count());
    }

    [Fact]
    public void AGroupGrantQueuesOneTriggerPerBearerAtUpkeep()
    {
        Measure(0, installGrant: false);
        Measure(1, installGrant: true);
        Measure(10, installGrant: true);
        Measure(100, installGrant: false);
        Measure(100, installGrant: true);

        void Measure(int size, bool installGrant)
        {
            using var game = Table.New();
            using var scope = game.Game.EnterScope();
            for (var i = 0; i < size; i++) game.Place(game.Alice, "Grizzly Bears");
            if (installGrant) game.Place(game.Bob, "Pendrell Mists");
            var checks = AllocationMeasurement.MinimumBytes(() =>
            {
                for (var i = 0; i < 100; i++) game.CheckStateBasedActions();
            });
            Assert.Equal(0, game.Services.Triggers.PendingCount);
            var upkeep = new StepStartedEvent(StepStateType.Upkeep, game.Alice);
            var eventBytes = AllocationMeasurement.MeasureBytes(() => game.Services.EventBus.Publish(upkeep),
                    () => game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(0)))
                .AtMost(installGrant ? 16_384L + 6_144L * size : 4_096L, $"Publishing upkeep for {size} creatures.");
            Assert.Equal(installGrant ? size : 0, game.Services.Triggers.PendingCount);
            output.WriteLine($"{size} creatures, grant {installGrant}: {checks:N0} bytes across 100 state checks, "
                + $"{eventBytes:N0} bytes to publish one upkeep");
        }
    }
}
