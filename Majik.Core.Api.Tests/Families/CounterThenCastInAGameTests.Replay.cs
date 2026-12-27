using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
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

public sealed partial class CounterThenCastInAGameTests
{
    [Theory, InlineData("accept"), InlineData("decline"), InlineData("concede")]
    public async Task ReplayAndNestedForkAtTheStackTargetAndAtTheExiledCard(string answer)
    {
        const int seed = 4413;
        using var timer = new CancellationTokenSource(HangGuard.Bound);
        var ct = timer.Token;
        using var liveIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var incoming = Channel.CreateUnbounded<PromptDto>();
        using var listening = live.SubscribePrompts(prompt => incoming.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 1, maxTurns: 1, rng: new GameRandom(seed), ct: ct);
        var bearId = live.Bob.Zones.Hand.CardsView.Single(card => card.Name == "Grizzly Bears").InstanceId;
        var dragonId = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Dragon).InstanceId;
        var target = await Next(incoming);
        while (target.StackCandidates is null)
        {
            var cast = target.LegalActions?.CastOptions?.FirstOrDefault(option => option.CardInstanceId == bearId
                || !live.LiveStack.IsEmpty && option.CardInstanceId == dragonId);
            var command = cast is null ? Default(live, target) : new CastSpellCommand(cast.CardInstanceId, [], null, null, cast.Id);
            target = await Submit(live, incoming, target, command);
        }
        Assert.Equal(live.Alice.Id, target.PlayerId);
        var targetId = Assert.Single(target.StackCandidates!).Id;
        var beforeCounter = RoundTrip(live);
        var liveMoves = RecordMoves(live);
        var offer = await ToOffer(live, incoming, target, targetId);
        var exiled = Exiled(live).Ref;
        var afterExile = RoundTrip(live);

        if (answer == "concede")
        {
            await live.ConcedeAsync(live.Alice.Id).WaitAsync(ct);
            Assert.True(live.Alice.HasLost);
            Assert.Equal(ZoneType.Exile, Exiled(live).Zone);
            Assert.True(live.LiveStack.IsEmpty);
            return;
        }

        var accept = answer == "accept";
        var expected = await Finish(live, incoming, offer, accept);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayChannel = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(beforeCounter, replayChannel);
        var replayTarget = await Current(replayChannel);
        Assert.Equal(targetId, Assert.Single(replayTarget.StackCandidates!).Id);
        var replayMoves = RecordMoves(replay);
        var replayOffer = await ToOffer(replay, replayChannel, replayTarget, targetId);
        Assert.Equal(exiled, Exiled(replay).Ref);

        var forkChannel = Channel.CreateUnbounded<PromptDto>();
        using (DeterministicIdScope.Push(new DeterministicIdSource(seed)))
        using (var fork = await Restore(afterExile, forkChannel))
        {
            var forkOffer = await Current(forkChannel);
            Assert.Equal(exiled, Exiled(fork).Ref);
            Assert.NotEqual(expected, await Finish(fork, forkChannel, forkOffer, !accept));
        }

        Assert.Equal(exiled, Exiled(replay).Ref);
        Assert.Equal(expected, await Finish(replay, replayChannel, replayOffer, accept));
        Assert.Equal(liveMoves, replayMoves);
        Assert.Equal((ZoneType.Stack, ZoneType.Exile), liveMoves[0]);

        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Dragon], Battlefield: Enumerable.Repeat("Island", 6).ToArray()),
            new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Forest", "Forest"]), new Seat(), new Seat()).Facade;
        static GameSnapshot RoundTrip(GameFacade game) =>
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        Card Exiled(GameFacade game) => Assert.IsAssignableFrom<Card>(
            Assert.Single(game.Bob.Zones.Exile.CardsView, card => card.InstanceId == bearId));

        List<(ZoneType From, ZoneType To)> RecordMoves(GameFacade game)
        {
            var moves = new List<(ZoneType, ZoneType)>();
            game.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.Card.InstanceId == bearId) moves.Add((move.FromZone, move.ToZone));
            });
            return moves;
        }

        async Task<PromptDto> ToOffer(GameFacade game, Channel<PromptDto> channel, PromptDto choose, Guid id)
        {
            var prompt = await Submit(game, channel, choose, new ChooseTargetsCommand([id]));
            while (!prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
                prompt = await Submit(game, channel, prompt, Default(game, prompt));
            Assert.Equal(game.Alice.Id, prompt.PlayerId);
            Assert.IsType<TriggeredAbility>(game.LiveStack.CurrentlyResolving);
            return prompt;
        }

        async Task<string> Finish(GameFacade game, Channel<PromptDto> channel, PromptDto pending, bool cast)
        {
            var prompt = await Submit(game, channel, pending, new ChooseYesNoCommand(cast));
            while (!game.LiveStack.IsEmpty)
                prompt = await Submit(game, channel, prompt, Default(game, prompt));
            if (cast) Assert.Contains(game.Alice.Zones.Battlefield.CardsView, card => card.InstanceId == bearId);
            else Assert.Equal(bearId, Exiled(game).InstanceId);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }

        async Task<GameFacade> Restore(GameSnapshot saved, Channel<PromptDto> channel) =>
            await GameFacade.FromSnapshot(saved, Position,
                game => game.SubscribePrompts(prompt => channel.Writer.TryWrite(prompt)), ct).WaitAsync(ct);
        async Task<PromptDto> Current(Channel<PromptDto> channel)
        {
            var prompt = await Next(channel);
            while (channel.Reader.TryRead(out var newer)) prompt = newer;
            return prompt;
        }
        async Task<PromptDto> Submit(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }, ct).WaitAsync(ct);
            return await Next(channel);
        }
        ValueTask<PromptDto> Next(Channel<PromptDto> channel) => channel.Reader.ReadAsync(ct);
        static GameCommand Default(GameFacade game, PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
            ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt);
    }
}
