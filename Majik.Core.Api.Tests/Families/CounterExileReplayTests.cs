using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CounterExileReplayTests
{
    [Theory, InlineData(2, false), InlineData(4, false), InlineData(4, true)]
    public async Task TheOfferedSpellSurvivesReplayUntilItLeavesTheStack(int seats, bool ownerConcedes)
    {
        const int seed = 54;
        using var stop = new CancellationTokenSource(HangGuard.Bound);
        using var identities = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var offered = Channel.CreateUnbounded<PromptDto>();
        using var listen = live.SubscribePrompts(prompt => offered.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 1, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
        var bears = live.Bob.Zones.Hand.CardsView.Single(card => card.Name == "Grizzly Bears");
        var dissipate = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Dissipate");
        var pending = await Next(offered);
        while (pending.StackCandidates is null)
        {
            var options = pending.LegalActions?.CastOptions;
            var cast = options?.FirstOrDefault(option => option.CardInstanceId == bears.InstanceId
                || !live.LiveStack.IsEmpty && option.CardInstanceId == dissipate.InstanceId);
            var answer = cast is null ? Default(live, pending) : new CastSpellCommand(cast.CardInstanceId, [], null, null, cast.Id);
            await Answer(live, pending, answer);
            pending = await Next(offered);
        }
        Assert.Equal(live.Alice.Id, pending.PlayerId);
        var choice = Assert.Single(pending.StackCandidates);
        if (ownerConcedes)
        {
            await live.ConcedeAsync(live.Bob.Id).WaitAsync(stop.Token);
            Assert.True(live.LiveStack.IsEmpty);
            Assert.DoesNotContain(bears, live.Bob.Zones.Exile.CardsView);
            Assert.True(Assert.IsAssignableFrom<Card>(bears).HasLeftTheGame);
            return;
        }
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var outcome = await Finish(live, offered, pending, choice.Id);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(saved, Position,
            game => game.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt)), stop.Token).WaitAsync(stop.Token);
        var restoredPrompt = await Next(repeated);
        while (repeated.Reader.TryRead(out var newer)) restoredPrompt = newer;
        Assert.Equal(JsonSerializer.Serialize(choice), JsonSerializer.Serialize(Assert.Single(restoredPrompt.StackCandidates!)));
        Assert.Equal(outcome, await Finish(restored, repeated, restoredPrompt, choice.Id));

        GameFacade Position()
        {
            var counter = new Seat(Hand: ["Dissipate"], Battlefield: ["Island", "Island", "Island"]);
            var creature = new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Forest", "Forest"]);
            return (seats == 2 ? LiveTable.Create(counter, creature)
                : LiveTable.Create(counter, creature, new Seat(), new Seat())).Facade;
        }

        async Task<(ObjectRef, string)> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto targetPrompt, Guid target)
        {
            var events = new List<string>();
            game.EventBus.Subscribe<SpellCounteredEvent>(ev => events.Add(ev.CounteredSpell.Id == target ? "counter" : "other counter"));
            game.EventBus.Subscribe<CardMovedEvent>(ev =>
            {
                if (ev.Card.InstanceId == bears.InstanceId) events.Add($"{ev.FromZone} to {ev.ToZone}");
            });
            await Answer(game, targetPrompt, new ChooseTargetsCommand([target]));
            var prompt = await Next(prompts);
            while (!game.LiveStack.IsEmpty || !game.Bob.Zones.Exile.CardsView.Any(card => card.Name == "Grizzly Bears"))
            {
                await Answer(game, prompt, Default(game, prompt));
                prompt = await Next(prompts);
            }
            Assert.Equal(new[] { "counter", "Stack to Exile" }, events);
            var exiled = Assert.IsAssignableFrom<Card>(Assert.Single(game.Bob.Zones.Exile.CardsView));
            Assert.Equal(ZoneType.Exile, exiled.Zone);
            return (exiled.Ref, StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true));
        }

        Task Answer(GameFacade game, PromptDto prompt, GameCommand command) =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }, stop.Token).WaitAsync(stop.Token);
        ValueTask<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync(stop.Token);
        static GameCommand Default(GameFacade game, PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
            ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt);
    }
}
