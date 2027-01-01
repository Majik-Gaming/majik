using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CumulativeUpkeepInAGameTests
{
    [Fact]
    public async Task AWaitingUpkeepTriggerResolvesIndependentlyInTheFork()
    {
        using var live = NodePilot.Table.New();
        var you = live.Alice;
        var wolf = (Permanent)live.Place(you, "Arctic Wolves");
        CountersService.Add(wolf, CounterType.Age);
        SandboxGame? fork = null;
        live.SetTurn(you);
        live.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            live.AddMana(you, "4");
            fork = SandboxGame.From(live.Players, new GameRandom(1),
                player => new ScriptedAgent { PlainAnswers = true, OtherDeclarativeYesNoAnswer = question => true },
                live.Services.Stack, live.Services.TurnState, live.Services.Cards);
            return PriorityAction.Pass;
        });
        live.Script(you).OtherDeclarativeYesNoAnswer = _ => false;
        await live.BeginStepAsync(StepStateType.Upkeep);

        Assert.NotNull(fork);
        Assert.True(fork.State.IsComplete);
        Assert.Equal(ZoneType.Graveyard, wolf.Zone);
        var copied = (Permanent)fork.State.CardMap[wolf.InstanceId];
        Assert.Equal(1, copied.Counters.Count(CounterType.Age));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Battlefield, copied.Zone);
        Assert.Equal(2, copied.Counters.Count(CounterType.Age));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task ADepartureDuringTheColorChoiceOnlyStopsPaymentIfThePayerLeaves(int leavingSeat)
    {
        const string name = "Arctic Nishoba";
        const int seed = 70224;
        var table = LiveTable.CreateWithDefinitions(PrintedUpkeepDefinition(name),
            new Seat(Battlefield: [name, "Forest", "Plains"]), new Seat(), new Seat(), new Seat());
        using var live = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
        CountersService.Add(source, CounterType.Age);
        var lands = table.Alice.Zones.Battlefield.CardsView.OfType<Land>().ToArray();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var choice = await Next();
        while (!choice.ExpectedKinds.Contains(nameof(ChooseModeCommand)))
        {
            await live.SubmitAsync(SnapshotReplayTests.NextCommand(live, choice) with { PlayerId = choice.PlayerId })
                .WaitAsync(HangGuard.Bound);
            choice = await Next();
        }
        Assert.Equal(2, source.Counters.Count(CounterType.Age));

        var next = await LiveTable.ConcedeAndReadPromptAsync(live, live.Seats[leavingSeat].Id, prompts.Reader);
        Assert.True(live.Seats[leavingSeat].HasLost);
        if (leavingSeat == 0)
        {
            Assert.False(live.RemoteAgentOf(table.Alice.Id).HasPending);
            Assert.All(lands, land => Assert.False(land.IsTapped));
            return;
        }

        Assert.Equal(choice.PlayerId, next.PlayerId);
        Assert.Contains(nameof(ChooseModeCommand), next.ExpectedKinds);
        await live.SubmitAsync(new ChooseModeCommand(0) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        next = await Next();
        Assert.Contains("pay {W}{G}", next.YesNoView?.Question);
        await live.SubmitAsync(new ChooseYesNoCommand(true) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        next = await Next();
        Assert.Contains(nameof(ChooseManaCommand), next.ExpectedKinds);
        await live.SubmitAsync(new ChooseManaCommand([]) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        await Next();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(2, source.Counters.Count(CounterType.Age));
        Assert.All(lands, land => Assert.True(land.IsTapped));

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGameSavedAtThePaymentPromptCanReplayPaymentOrForkToDecline(bool pay)
    {
        const int seed = 70224;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        GameSnapshot? saved = null;
        string? paid = null;
        table.Observe = prompt =>
        {
            if (saved is null && prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))
                && live.LiveStack.CurrentlyResolving is TriggeredAbility { KeywordName: "Cumulative upkeep" })
                saved = live.SaveSnapshot();
            if (saved is not null && TappedLands(live) == 4)
                paid ??= Fingerprint(live);
        };
        await table.RunAsync(_ => null);
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(paid);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var next = await Next();
        while (prompts.Reader.TryRead(out var newer)) next = newer;
        Assert.Contains(nameof(ChooseYesNoCommand), next.ExpectedKinds);
        await restored.SubmitAsync(new ChooseYesNoCommand(pay) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        next = await Next();
        if (!pay)
        {
            Assert.Contains(restored.Alice.Zones.Graveyard.CardsView, card => card.Name == "Arctic Wolves");
            Assert.Equal(0, TappedLands(restored));
            Assert.Contains(live.Alice.Zones.Battlefield.CardsView, card => card.Name == "Arctic Wolves");
            return;
        }
        if (next.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
        {
            await restored.SubmitAsync(new ChooseManaCommand([]) { PlayerId = next.PlayerId })
                .WaitAsync(HangGuard.Bound);
            await Next();
        }
        Assert.Equal(4, TappedLands(restored));
        Assert.Equal(paid, Fingerprint(restored));

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        static int TappedLands(GameFacade game) => game.Alice.Zones.Battlefield.CardsView.OfType<Land>().Count(land => land.IsTapped);
        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: ["Arctic Wolves", "Wastes", "Wastes", "Wastes", "Wastes"]),
                new Seat(), new Seat(), new Seat());
            table.Seed = seed;
            table.KeepOpeningHands = true;
            CountersService.Add((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Arctic Wolves"), CounterType.Age);
            return table;
        }
    }
}
