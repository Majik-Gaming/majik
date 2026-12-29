using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class QuotedTokenReplayTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Nest Invader", "Forest", 2, "Eldrazi Spawn Token")]
    [InlineData("Edgewall Pack", "Mountain", 4, "Rat Token")]
    public async Task SeededFourSeatBotsCreateTheQuotedToken(string card, string land, int mana, string token)
    {
        const int seed = 6209;
        var seat = new Seat();
        var opening = new Seat(Hand: [card], Battlefield: Land(land, mana), Wastes: 0,
            Library: [.. Land(land, 18), .. Enumerable.Repeat(card, 6)]);
        using var game = LiveTable.Create(opening, seat, seat, seat).Facade;
        var entered = new List<string>();
        foreach (var player in game.Seats)
            game.ReplaceAgent(player.Id, BotSeat.Create(player, "Midrange", seed));
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card.Controller == game.Alice)
                entered.Add(move.Card.Name);
        });

        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 12, rng: new GameRandom(seed));
        await game.FullGameTask!.WaitAsync(HangGuard.Bound);

        Assert.Contains(card, entered);
        Assert.Contains(token, entered);
    }

    [Fact]
    public async Task SavingAndReplayingTheSpawnPreservesItsIntrinsicManaAbility()
    {
        const int seed = 1709;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Nest Invader"], Battlefield: Land("Forest", 2)), new Seat(), new Seat(), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        using var stop = new CancellationTokenSource();
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 4, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var spell = game.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Nest Invader");
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (Spawn(game) is null)
            {
                GameCommand command = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                    ? new CastSpellCommand(spell.InstanceId, [], null, null)
                    : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                    : SnapshotReplayTests.NextCommand(game, prompt);
                await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            }

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);
            Assert.Equal(StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount),
                StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
            var mana = Assert.Single(Assert.IsAssignableFrom<Permanent>(Spawn(replay)).EffectiveAbilities.OfType<ManaAbility>());
            Assert.False(mana.TapsAsCost);
            Assert.True(mana.CostSacrificesOnlyItsSource);
        }
        finally
        {
            await stop.CancelAsync();
        }
    }

    private static string[] Land(string name, int count) => [.. Enumerable.Repeat(name, count)];

    private static Permanent? Spawn(GameFacade game) => game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
        .SingleOrDefault(card => card is { IsToken: true, Name: "Eldrazi Spawn Token" });
}
