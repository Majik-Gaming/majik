using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.PutCountersCostInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 601.2g-h, 602.2b, 614.5, 616.1. Stop before committing, or suspend payment for an order.</summary>
[WholeCards.OwnCardRows("the timing of payment for a fixture's activated ability")]
public sealed class PutCountersCostFacadeTests
{
    private const int Seed = 352461831;

    private static LiveTable Position(int seats, bool borrowed = false)
    {
        var table = LiveTable.CreateWithRepository(CardData.EmbeddedCardRepository.Shared,
            [new Seat(Battlefield: ["Island", "Island"]), .. Enumerable.Repeat(new Seat(), seats - 1)]);
        var owner = borrowed ? table.Bob : table.Alice;
        var source = (Permanent)DefinitionBuild.Build(BookDefinition(), owner);
        table.Facade.Place(owner, source, ZoneType.Battlefield);
        if (borrowed) table.Facade.Game.Services.Effects.Register(ControlEffects.Gain(source, table.Alice));
        return table;
    }

    private static Permanent Source(GameFacade game) =>
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == "Cost Fixture");

    private static ActivateAbilityCommand Activate(Permanent source) => new(source.InstanceId, Draw(source).Id);

    [Fact]
    public async Task CancelAtTheManaQuestionLeavesTheSourceAndLandsUntouched()
    {
        var table = Position(3);
        using var game = table.Facade;
        var book = Source(game);
        var cancelled = false;
        table.CancelAt = p => p.ExpectedKinds.Contains(nameof(ChooseManaCommand)) && (cancelled = true);
        await table.RunAsync(table.InMain(() => Activate(book)));
        table.Problems.Should().BeEmpty();
        cancelled.Should().BeTrue();
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Should().OnlyContain(p => !p.IsTapped);
        book.Counters.Count(CounterType.Page).Should().Be(0);
        game.Alice.ManaPool.Total.Should().Be(0);
        game.LiveStack.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 3)]
    [InlineData(-1, 0)]
    [InlineData(-1, 0, true)]
    public async Task OrderingTwoOneShotReplacementsCommitsOnceUnlessThePayerLeaves(int order, int expected, bool borrowed = false)
    {
        var table = Position(3, borrowed);
        using var game = table.Facade;
        var book = Source(game);
        foreach (var change in new Func<int, int>[] { n => n + 1, n => n * 2 })
            game.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
                (i, _) => i.Target == book && i.Type == CounterType.Page,
                (i, _) => i with { Amount = change(i.Amount) }, oneShot: true));
        var placements = new List<CounterAddedEvent>();
        game.EventBus.Subscribe<CounterAddedEvent>(placements.Add);
        var questions = new List<PromptDto>();
        Task? concession = null;
        table.Observe = prompt =>
        {
            if (prompt.ModeOptions?.Count != 2) return;
            questions.Add(prompt);
            if (order < 0) concession = game.ConcedeAsync(game.Alice.Id);
        };
        table.CancelPrompt = prompt => concession is not null && prompt.PlayerId == game.Alice.Id;
        if (order >= 0) table.ModeAnswer = order;
        await table.RunAsync(table.InMain(() => Activate(book)));
        table.Problems.Should().BeEmpty();
        questions.Should().ContainSingle().Which.PlayerId.Should().Be(game.Alice.Id);
        if (order < 0)
        {
            await concession!.WaitAsync(HangGuard.Bound);
            game.Alice.HasLost.Should().BeTrue();
            game.Replacements.Registered<CounterAddIntent>().Should().HaveCount(2);
            placements.Should().BeEmpty();
            game.LiveStack.IsEmpty.Should().BeTrue();
            if (borrowed)
            {
                book.Controller.Should().BeSameAs(game.Bob);
                book.Counters.Count(CounterType.Page).Should().Be(0);
            }
            return;
        }
        placements.Should().ContainSingle().Which.Amount.Should().Be(expected);
        book.Counters.Count(CounterType.Page).Should().Be(expected);
        game.Replacements.Registered<CounterAddIntent>().Should().BeEmpty();
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task SavedPaymentReplaysOnceBeforeTheInstruction(int seats, bool draw)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats).Facade;
        var book = Source(live);
        var ability = draw ? Draw(book) : Scry(book);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == book.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt);
        var hand = live.Alice.Zones.Hand.Count;
        prompt = await Answer(live, prompts, prompt, new ActivateAbilityCommand(book.InstanceId, ability.Id));
        if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
            prompt = await Answer(live, prompts, prompt, new ChooseManaCommand([]));
        prompt.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
        live.LiveStack.Count.Should().Be(1);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var restored = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position(seats).Facade,
            f => f.SubscribePrompts(p => restored.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var current = await Next(restored);
        while (restored.Reader.TryRead(out var later)) current = later;

        async Task<string> Resolve(GameFacade game, Channel<PromptDto> queue, PromptDto at)
        {
            var source = Source(game);
            game.Alice.Zones.Hand.Count.Should().Be(hand);
            source.IsTapped.Should().BeTrue();
            source.Counters.Count(CounterType.Page).Should().Be(1);
            var top = game.Alice.Zones.Library.GetCards().First();
            while (at.ScryView is null && !game.LiveStack.IsEmpty)
                at = await Answer(game, queue, at, new PassPriorityCommand());
            if (!draw)
            {
                at.PlayerId.Should().Be(game.Alice.Id);
                at.ScryView.Should().ContainSingle().Which.InstanceId.Should().Be(top.InstanceId);
                await Assert.ThrowsAsync<InvalidOperationException>(() => game.SubmitAsync(
                    new ChooseScryCommand([source.InstanceId], []) { PlayerId = at.PlayerId }));
                await Answer(game, queue, at, new ChooseScryCommand([top.InstanceId], []));
                game.Alice.Zones.Library.GetCards().Last().Should().BeSameAs(top);
            }
            game.LiveStack.IsEmpty.Should().BeTrue();
            source.Counters.Count(CounterType.Page).Should().Be(1);
            game.Alice.Zones.Hand.Count.Should().Be(hand + (draw ? 1 : 0));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
        (await Resolve(replay, restored, current)).Should().Be(await Resolve(live, prompts, prompt));
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto at, GameCommand? command = null)
    {
        command ??= SnapshotReplayTests.NextCommand(game, at);
        await game.SubmitAsync(command with { PlayerId = at.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
