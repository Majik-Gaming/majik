using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class FusedSplitSpellsInAGameTests
{
    [Theory]
    [InlineData("second target")]
    [InlineData("payment")]
    [InlineData("stack")]
    public async Task JsonSnapshotKeepsTheFusedCastAtEachCheckpoint(string checkpoint)
    {
        const int seed = 702102;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(Wear)!);
        var definition = Assert.IsType<GeneratedCard>(generated.Card).Definition;
        var definitions = new Dictionary<string, CardDefinition> { [Wear] = definition };

        GameFacade Position() => LiveTable.CreateWithDefinitions(definitions,
            new Seat(Hand: [Wear], Battlefield: ["Mountain", "Mountain", "Plains"]),
            new Seat(Battlefield: ["Mind Stone"]), new Seat(Battlefield: ["Glorious Anthem"]), new Seat()).Facade;

        using var live = Position();
        var liveFlow = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => liveFlow.Writer.TryWrite(prompt));
        var card = Assert.Single(live.Alice.Zones.Hand.CardsView, c => c.Name == Wear);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));

        var cast = false;
        var targets = 0;
        var parked = false;
        var prompt = await Next(liveFlow);
        for (var i = 0; i < 48; i++)
        {
            parked = checkpoint switch
            {
                "second target" => targets == 1 && NeedsTarget(prompt),
                "payment" => NeedsMana(prompt),
                _ => live.LiveStack.Top is Spell,
            };
            if (parked) break;
            await Submit(live, prompt, Answer(live, prompt, ref cast, ref targets));
            prompt = await Next(liveFlow);
        }
        Assert.True(parked);
        Assert.True(cast);
        Assert.Equal(checkpoint == "second target" ? 1 : 2, targets);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayFlow = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: game => game.SubscribePrompts(message => replayFlow.Writer.TryWrite(message)))
            .WaitAsync(HangGuard.Bound);
        var restored = await Next(replayFlow);
        while (replayFlow.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        if (checkpoint == "payment")
        {
            var cancelFlow = Channel.CreateUnbounded<PromptDto>();
            using var cancelled = await GameFacade.FromSnapshot(snapshot, Position,
                onFacadeCreated: game => game.SubscribePrompts(message => cancelFlow.Writer.TryWrite(message)))
                .WaitAsync(HangGuard.Bound);
            var atPayment = await Next(cancelFlow);
            while (cancelFlow.Reader.TryRead(out var later)) atPayment = later;
            Assert.True(NeedsMana(atPayment));
            await Submit(cancelled, atPayment, new CancelCastCommand());
            var afterCancel = await Next(cancelFlow);
            Assert.Contains(cancelled.Alice.Zones.Hand.CardsView, c => c.InstanceId == card.InstanceId);
            Assert.Contains(afterCancel.LegalActions!.CastOptions!, option =>
                option.CardInstanceId == card.InstanceId && option.Id == "fuse");
            Assert.Empty(cancelled.LiveStack.GetAll());
            Assert.Equal(Fingerprint(live), Fingerprint(replay));
        }

        var original = await Finish(live, liveFlow, prompt, targets);
        var rebuilt = await Finish(replay, replayFlow, restored, targets);
        Assert.Equal(original, rebuilt);

        GameCommand Answer(GameFacade game, PromptDto next, ref bool offered, ref int choices)
        {
            if (OrdinarySplitSpellsInAGameTests.Offer(next, card, "fuse", ref offered) is { } fuse) return fuse;
            if (NeedsMana(next)) return new ChooseManaCommand([]);
            if (!NeedsTarget(next)) return SnapshotReplayTests.NextCommand(game, next);
            var target = choices++ == 0
                ? game.Bob.Zones.Battlefield.CardsView.Single(c => c.Name == "Mind Stone")
                : game.Seats[2].Zones.Battlefield.CardsView.Single(c => c.Name == "Glorious Anthem");
            return new ChooseTargetsCommand([target.InstanceId]);
        }

        async Task<string> Finish(GameFacade game, Channel<PromptDto> flow, PromptDto next, int choices)
        {
            var moves = new List<string>();
            game.EventBus.Subscribe<CardMovedEvent>(e =>
            {
                if (e.ToZone == ZoneType.Graveyard) moves.Add(e.Card.Name);
            });
            var offered = true;
            for (var i = 0; i < 24 && !game.Alice.Zones.Graveyard.CardsView.Any(c => c.Name == Wear); i++)
            {
                if (game.LiveStack.Top is Spell spell)
                {
                    Assert.Equal(card.InstanceId, spell.Card.InstanceId);
                    Assert.Equal(2, spell.ChosenTargets.Count);
                }
                await Submit(game, next, Answer(game, next, ref offered, ref choices));
                next = await Next(flow);
            }
            Assert.Equal(new[] { "Mind Stone", "Glorious Anthem", Wear }, moves);
            return Fingerprint(game);
        }
    }

    private static bool NeedsTarget(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand));
    private static bool NeedsMana(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand));
    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Game.Services.Triggers.PendingCount, includeStackIdentity: true);
    private static Task<PromptDto> Next(Channel<PromptDto> flow) => flow.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    private static async Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
