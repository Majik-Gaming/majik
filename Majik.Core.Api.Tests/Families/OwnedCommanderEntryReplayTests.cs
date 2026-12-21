using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OwnedCommanderEntryReplayTests
{
    private const int Seed = 349895614;
    private const string Source = "Hellkite Courser";
    private const string Commander = "Kari Zev, Skyship Raider";

    [Fact]
    public async Task SavingAtTheChoiceReplaysTheEntryAndReturnOfTheSameCommander()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var source = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Source);
        var commander = (Permanent)live.Alice.Zones.Command.CardsView.Single();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        var liveReturns = new List<ObjectRef>();
        using var liveSubscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        ObserveReturn(live, liveReturns);

        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(source.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt);
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(source));
        while (prompt.ChoiceOptions?.Any(option => option.Id == commander.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        var replayReturns = new List<ObjectRef>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position, facade =>
        {
            ObserveReturn(facade, replayReturns);
            facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next));
        }).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;

        Assert.Equal(await Finish(live, prompts, prompt, liveReturns),
            await Finish(replay, replayPrompts, restored, replayReturns));
        Assert.Equal(Assert.Single(liveReturns), Assert.Single(replayReturns));
    }

    private static GameFacade Position() => LiveTable.CreateCommander(
        new Seat(Hand: [Source], Battlefield: Enumerable.Repeat("Mountain", 6).ToArray()), Commander,
        new Seat(), "Isamaru, Hound of Konda").Facade;

    private static void ObserveReturn(GameFacade facade, List<ObjectRef> returned) =>
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Command, ObjectThatLeft: { } before }
                && move.Card.Name == Commander) returned.Add(before);
        });

    private static async Task<string> Finish(GameFacade facade, Channel<PromptDto> prompts, PromptDto offer, List<ObjectRef> returned)
    {
        var commander = (Permanent)facade.Alice.Zones.Command.CardsView.Single();
        Assert.Equal(facade.Alice.Id, offer.PlayerId);
        Assert.Equal(0, offer.ChoiceView!.Min);
        Assert.Equal(commander.InstanceId, Assert.Single(offer.ChoiceOptions!).Id);

        var current = await Answer(facade, prompts, offer, new ChoiceCommand(offer.ChoiceView.Kind, [commander.InstanceId]));
        Assert.Equal(ZoneType.Battlefield, commander.Zone);
        Assert.True(commander.HasEffectiveKeyword("Haste"));
        var entered = commander.Ref;
        while (returned.Count == 0) current = await Answer(facade, prompts, current);

        Assert.Equal(entered, Assert.Single(returned));
        Assert.Equal(ZoneType.Command, commander.Zone);
        Assert.Equal(0, facade.Game.Commanders.TaxOn(commander, facade.Alice));
        return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt,
        GameCommand? answer = null)
    {
        answer ??= prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
            ? new ChooseManaCommand([])
            : SnapshotReplayTests.NextCommand(facade, prompt);
        await facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
