using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class QuotedManaInAGameTests
{
    [Theory]
    [InlineData(2, "Grizzly Bears")]
    [InlineData(2, "Hill Giant")]
    [InlineData(4, "Grizzly Bears")]
    [InlineData(4, "Hill Giant")]
    public async Task AChoiceOfGrantedManaSourceReplaysFromThePaymentPrompt(int seats, string chosenBearer)
    {
        const int seed = 359;
        using var deadline = new CancellationTokenSource(HangGuard.Bound);
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var subscription = live.SubscribePrompts(prompt => originalPrompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: deadline.Token);
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Merfolk of the Pearl Trident");
        var original = await Next(originalPrompts);
        while (original.ManaPayment is null)
        {
            var command = original.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, original);
            await live.SubmitAsync(command with { PlayerId = original.PlayerId }, deadline.Token);
            original = await Next(originalPrompts);
        }

        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Pay(live, originalPrompts, original);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(save, Position,
            game => game.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)), deadline.Token);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(JsonSerializer.Serialize(original.ManaPayment?.PayableSources),
            JsonSerializer.Serialize(restored.ManaPayment?.PayableSources));
        Assert.Equal(expected, await Pay(replay, replayPrompts, restored));

        GameFacade Position()
        {
            var owner = new Seat(Hand: ["Merfolk of the Pearl Trident"],
                Battlefield: ["Cryptolith Rite", "Grizzly Bears", "Hill Giant"], Library: ScenarioKit.Library);
            var other = new Seat(Library: ScenarioKit.Library);
            return (seats == 2 ? LiveTable.Create(owner, other) : LiveTable.Create(owner, other, other, other)).Facade;
        }

        Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync(deadline.Token).AsTask();

        async Task<string> Pay(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
        {
            var bearer = (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == chosenBearer);
            await game.SubmitAsync(new ChooseManaCommand([bearer.InstanceId]) { PlayerId = prompt.PlayerId }, deadline.Token);
            await Next(prompts);
            Assert.True(bearer.IsTapped);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }
}
