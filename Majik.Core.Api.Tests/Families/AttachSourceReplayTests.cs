using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttachSourceReplayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayKeepsTheAnnouncedBearer(bool stacked)
    {
        const int seed = 54;
        const string name = "Baseball Bat";
        using var stop = new CancellationTokenSource(HangGuard.Bound);
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var watch = live.SubscribePrompts(prompt => queue.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
        var bat = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == name);
        var chosen = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Craw Wurm").InstanceId;

        var pending = await Next(queue);
        while (pending.TargetsView is null)
        {
            var option = pending.LegalActions?.CastOptions?.FirstOrDefault(cast => cast.CardInstanceId == bat.InstanceId);
            await Answer(live, pending, option is null ? Default(live, pending)
                : new CastSpellCommand(option.CardInstanceId, [], null, null, option.Id));
            pending = await Next(queue);
        }
        Assert.Equal(live.Alice.Id, pending.PlayerId);
        Assert.Contains(pending.Candidates!, candidate => candidate.InstanceId == chosen);
        if (stacked)
        {
            await Answer(live, pending, new ChooseTargetsCommand([chosen]));
            pending = await Next(queue);
        }
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, queue, pending);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            game => game.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt)), stop.Token).WaitAsync(stop.Token);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(pending.PlayerId, restored.PlayerId);
        Assert.Equal(pending.ExpectedKinds, restored.ExpectedKinds);
        var actual = await Finish(replay, repeated, restored);
        Assert.Equal(expected.State, actual.State);
        Assert.Equal(expected.Resolved, actual.Resolved);

        if (!stacked)
        {
            using var departureIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var departurePrompts = Channel.CreateUnbounded<PromptDto>();
            using var departure = await GameFacade.FromSnapshot(saved, Position,
                game => game.SubscribePrompts(prompt => departurePrompts.Writer.TryWrite(prompt)), stop.Token).WaitAsync(stop.Token);
            var interrupted = await Next(departurePrompts);
            while (departurePrompts.Reader.TryRead(out var later)) interrupted = later;
            Assert.NotNull(interrupted.TargetsView);
            await departure.ConcedeAsync(interrupted.PlayerId).WaitAsync(stop.Token);
            Assert.NotEqual(interrupted.PlayerId, (await Next(departurePrompts)).PlayerId);
            Assert.DoesNotContain(departure.Alice.Zones.Battlefield.CardsView, card => card.Name == name);
            Assert.True(departure.LiveStack.IsEmpty);
        }

        Task Answer(GameFacade game, PromptDto prompt, GameCommand command) =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }, stop.Token).WaitAsync(stop.Token);

        ValueTask<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync(stop.Token);

        async Task<(string State, Guid[] Resolved)> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
        {
            var resolutions = new List<Guid>();
            game.EventBus.Subscribe<StackObjectResolvedEvent>(entry => { if (entry.EntryId is { } id) resolutions.Add(id); });
            if (!stacked)
            {
                await Answer(game, prompt, new ChooseTargetsCommand([chosen]));
                prompt = await Next(prompts);
            }
            while (!game.LiveStack.IsEmpty)
            {
                await Answer(game, prompt, Default(game, prompt));
                prompt = await Next(prompts);
            }
            var equipment = (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == name);
            Assert.Equal(chosen, equipment.AttachedTo?.InstanceId);
            Assert.Single(resolutions);
            return (StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true),
                resolutions.ToArray());
        }

        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [name], Battlefield: ["Forest", "Plains", "Grizzly Bears", "Craw Wurm"]),
            new Seat(), new Seat(), new Seat()).Facade;

        static GameCommand Default(GameFacade game, PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
            ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt);
    }
}
