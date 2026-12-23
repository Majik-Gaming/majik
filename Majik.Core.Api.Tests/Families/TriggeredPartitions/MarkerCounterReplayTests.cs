using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Save and replay of the counters a trigger puts on its source. No printed card of these lines is built yet, so
/// a fixture row is seated by name: its lines are read and bound from its text, as a pool card's are.</summary>
public sealed class MarkerCounterReplayTests
{
    private const int Seed = 6940;
    private const string Name = "Counter Fixture";

    // CR 603.3, 122.1, 122.1a, 614.16: saved with the first ability on the stack and after both have resolved.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task ASaveWithTheAbilityOnTheStackReplaysTheSameCounters(int seats, bool doubled)
    {
        using var live = Position(seats, doubled);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));

        var offer = await Next(prompts.Reader);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            await live.SubmitAsync(SnapshotReplayTests.NextCommand(live, offer) with { PlayerId = offer.PlayerId })
                .WaitAsync(HangGuard.Bound);
            offer = await Next(prompts.Reader);
        }
        live.CurrentPhase.Should().Be(StepStateType.Upkeep);
        live.LiveStack.GetAll().OfType<TriggeredAbility>().Should().HaveCount(2)
            .And.OnlyContain(ability => ((TriggerProgram.FrameProgram)ability.Program!).Frame.Effect is EffectDef.PutCounters);
        var top = (TriggeredAbility)live.LiveStack.Top!;

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Replay(live, seats, doubled, f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)));
        var restored = await Next(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        var restoredTop = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        (restoredTop.Id, restoredTop.SourceObject, restoredTop.Controller.Id)
            .Should().Be((top.Id, top.SourceObject, top.Controller.Id));

        await Resolve(live, prompts.Reader, offer, doubled);
        await Resolve(replay, replayPrompts.Reader, restored, doubled);
        Fingerprint(replay).Should().Be(Fingerprint(live));

        // The counters themselves come back from a save made after they were put.
        using var later = await Replay(live, seats, doubled, null);
        Expect(later, doubled);
        Fingerprint(later).Should().Be(Fingerprint(live));
    }

    private static async Task Resolve(GameFacade game, ChannelReader<PromptDto> prompts, PromptDto offer, bool doubled)
    {
        var source = Source(game);
        source.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
        source.Counters.Count(CounterType.Oil).Should().Be(0);
        while (!game.LiveStack.IsEmpty)
        {
            await game.SubmitAsync(new PassPriorityCommand { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            offer = await Next(prompts);
        }
        Expect(game, doubled);
    }

    private static void Expect(GameFacade game, bool doubled)
    {
        var source = Source(game);
        var times = doubled ? 2 : 1;
        source.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(times);
        source.Counters.Count(CounterType.Oil).Should().Be(2 * times);
        source.GetEffectivePower().Should().Be(5 - times);
        source.GetEffectiveToughness().Should().Be(5 - times);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);

    private static Task<GameFacade> Replay(GameFacade game, int seats, bool doubled, Action<GameFacade>? ready) =>
        GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!,
            () => Position(seats, doubled), ready).WaitAsync(HangGuard.Bound);

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static Permanent Source(GameFacade game) => game.Alice.Zones.Battlefield.CardsView
        .OfType<Permanent>().Single(card => card.Name == Name);

    private static GameFacade Position(int seats, bool doubled)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        string[] battlefield = doubled ? [Name, "Doubling Season"] : [Name];
        return LiveTable.CreateWithRepository(new WithFixture(),
            [new Seat(Battlefield: battlefield), .. Enumerable.Repeat(new Seat(), seats - 1)]).Facade;
    }

    private sealed class WithFixture : ICardRepository
    {
        private static readonly CardEntity Row = new()
        {
            Name = Name, ManaCost = "{5}", TypeLine = "Artifact Creature — Construct", Power = "5", Toughness = "5",
            OracleText = "At the beginning of your upkeep, put a -1/-1 counter on this creature.\n"
                + "At the beginning of your upkeep, put two oil counters on this creature.",
            IsImplemented = true,
        };

        public CardEntity? GetByName(string name) => name == Name ? Row : EmbeddedCardRepository.Shared.GetByName(name);
        public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) => [.. names.Select(GetByName).OfType<CardEntity>()];
        public bool IsImplemented(string name) => name == Name || EmbeddedCardRepository.Shared.IsImplemented(name);
        public IReadOnlyList<CardEntity> Search(string? q, bool implementedOnly, int limit,
            IReadOnlyList<string>? colors = null, IReadOnlyList<string>? types = null, IReadOnlyList<int>? cmcBuckets = null) =>
            EmbeddedCardRepository.Shared.Search(q, implementedOnly, limit, colors, types, cmcBuckets);
        public void SetImplemented(string name, bool value) => throw new NotSupportedException();
    }
}
