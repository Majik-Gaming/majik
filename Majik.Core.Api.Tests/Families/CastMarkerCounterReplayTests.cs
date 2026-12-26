using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CastMarkerCounterReplayTests
{
    private const int Seed = 352461831;
    private const string Fixture = "Training Fixture";
    private const string Spell = "Revitalize";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoPendingCastTriggersReplayTheSameStrictThreshold(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (Firings(live).Length < 2)
        {
            var cast = prompt.PlayerId == live.Alice.Id
                ? prompt.LegalActions?.CastOptions?.FirstOrDefault(option =>
                    live.Alice.Zones.Hand.CardsView.Any(card => card.InstanceId == option.CardInstanceId && card.Name == Spell))
                : null;
            var command = cast is not null ? new CastSpellCommand(cast.CardInstanceId, [], null, null, cast.Id)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var restored = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position(seats),
            facade => facade.SubscribePrompts(p => restored.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var at = await Next(restored);
        while (restored.Reader.TryRead(out var newer)) at = newer;

        Firings(replay).Select(firing => (firing.Id, firing.SourceObject, firing.Controller.Id))
            .Should().Equal(Firings(live).Select(firing => (firing.Id, firing.SourceObject, firing.Controller.Id)));
        at.PlayerId.Should().Be(prompt.PlayerId);
        at.ExpectedKinds.Should().Equal(prompt.ExpectedKinds);
        (await Resolve(replay, restored, at)).Should().Be(await Resolve(live, prompts, prompt));
    }

    private static TriggeredAbility[] Firings(GameFacade game) => game.LiveStack.GetAll().OfType<TriggeredAbility>().ToArray();

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> queue, PromptDto at)
    {
        Count(game).Should().Be(2);
        while (!game.LiveStack.IsEmpty) at = await Answer(game, queue, at, new PassPriorityCommand());
        Count(game).Should().Be(3);
        game.Alice.LifeTotal.Should().Be(26);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto at, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = at.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }

    private static Permanent Source(GameFacade game) =>
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == Fixture);

    private static int Count(GameFacade game) => Source(game).Counters.Count(CounterType.Charge);

    private static GameFacade Position(int seats)
    {
        var game = LiveTable.CreateWithRepository(new WithFixture(),
            [new Seat(Hand: [Spell, Spell], Battlefield: [Fixture, "Plains", "Plains", "Plains", "Plains"]),
                .. Enumerable.Repeat(new Seat(), seats - 1)]).Facade;
        using var scope = game.Game.EnterScope();
        Source(game).Counters.Add(CounterType.Charge, 2);
        return game;
    }

    // The Post's copy activation has a separate proof. This fixture installs just its printed cast trigger.
    private sealed class WithFixture : ICardRepository
    {
        private static readonly CardEntity Row = new()
        {
            Name = Fixture, ManaCost = "{3}", TypeLine = "Artifact",
            OracleText = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName("Adaptive Training Post")!)[1].RecordText,
            IsImplemented = true,
        };

        public CardEntity? GetByName(string name) => name == Fixture ? Row : EmbeddedCardRepository.Shared.GetByName(name);
        public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) => [.. names.Select(GetByName).OfType<CardEntity>()];
        public bool IsImplemented(string name) => name == Fixture || EmbeddedCardRepository.Shared.IsImplemented(name);
        public IReadOnlyList<CardEntity> Search(string? q, bool implementedOnly, int limit,
            IReadOnlyList<string>? colors = null, IReadOnlyList<string>? types = null, IReadOnlyList<int>? cmcBuckets = null) =>
            throw new NotSupportedException();
        public void SetImplemented(string name, bool value) => throw new NotSupportedException();
    }
}
