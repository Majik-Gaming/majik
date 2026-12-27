using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GoadedDeclarationInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingWithTheCounterTriggerOnTheStackReplaysItsTargetAndResult(int seats)
    {
        const int seed = 173;
        using var live = Position();
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => queue.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 1, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(queue);
        while (live.LiveStack.Top is not TriggeredAbility
            { Program: TriggerProgram.FrameProgram { Frame.When: TriggerDef.PlayerAttacks { Goaded: true } } })
        {
            var command = prompt.AttackOptions is not null
                ? new DeclareAttackersCommand([new(Bear(live.Bob).InstanceId, live.Seats[seats == 2 ? 0 : 2].Id)])
                : prompt.TargetsView is not null ? new ChooseTargetsCommand([Bear(live.Alice).InstanceId])
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Submit(live, queue, prompt, command);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var restoredQueue = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(offer => restoredQueue.Writer.TryWrite(offer))).WaitAsync(HangGuard.Bound);
        var restored = await Next(restoredQueue);
        while (restoredQueue.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(live.LiveStack.GetEntryIds(), replay.LiveStack.GetEntryIds());

        Assert.Equal(await Resolve(live, queue, prompt), await Resolve(replay, restoredQueue, restored));

        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var you = new Seat(Battlefield: [Kang, "Grizzly Bears"]);
            var foe = new Seat(Battlefield: ["Grizzly Bears"]);
            var table = seats == 2 ? LiveTable.Create(you, foe) : LiveTable.Create(you, foe, new Seat(), new Seat());
            using (table.Facade.Game.EnterScope())
                Assert.True(table.Facade.Game.Goad(table.Alice, Bear(table.Bob)));
            return table.Facade;
        }
    }

    private static Permanent Bear(Player player) =>
        (Permanent)player.Zones.Battlefield.CardsView.Single(card => card.Name == "Grizzly Bears");

    private static async Task<string> Resolve(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
    {
        var counters = new List<CounterAddedEvent>();
        facade.EventBus.Subscribe<CounterAddedEvent>(counters.Add);
        while (!facade.LiveStack.IsEmpty)
            prompt = await Submit(facade, queue, prompt, new PassPriorityCommand());
        var target = Bear(facade.Alice);
        var placed = Assert.Single(counters);
        Assert.Equal((target.Ref, CounterType.PlusOnePlusOne, 1), (placed.Object, placed.CounterType, placed.Amount));
        Assert.Equal(1, target.Counters.Count(CounterType.PlusOnePlusOne));
        return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Submit(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
