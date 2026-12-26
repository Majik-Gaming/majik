using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticGoadReplayTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheClientsDesignationAndAttackRequirementsSurviveReplay(int seats)
    {
        const int seed = 352985194;
        Assert.Empty(CardPlayability.RefusedIn(["Shiny Impetus", "Koloth, Tribble Hunter", "Coercive Impetus"],
            EmbeddedCardRepository.Shared, seats));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var host = live.Bob.Zones.Battlefield.CardsView.Single();
        await live.StartFullGameAsync(firstPlayerSlot: 1, maxTurns: 1, rng: new GameRandom(seed));

        PromptDto offered;
        do
        {
            offered = await Next(prompts);
            if (offered.AttackOptions is not null && offered.PlayerId == live.Bob.Id) break;
            await Submit(live, offered, SnapshotReplayTests.NextCommand(live, offered));
        } while (true);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); }
        while (restored.AttackOptions is null || restored.PlayerId != replay.Bob.Id);

        Assert.Equal(JsonSerializer.Serialize(offered.AttackOptions), JsonSerializer.Serialize(restored.AttackOptions));
        await Declare(live, offered);
        await Declare(replay, restored);

        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var alice = new Seat(Battlefield: ["Shiny Impetus"]);
            var bob = new Seat(Battlefield: ["Grizzly Bears"]);
            var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            var aura = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Shiny Impetus");
            aura.AttachTo((Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears"));
            return table.Facade;
        }

        async Task Declare(GameFacade game, PromptDto prompt)
        {
            var card = Assert.Single(game.GetStateFor(game.Bob.Id)!.Players.Single(p => p.Id == game.Bob.Id).Battlefield.Cards);
            Assert.Equal([game.Alice.Id], card.GoaderIds);
            var option = Assert.Single(prompt.AttackOptions!);
            Assert.Equal(host.InstanceId, option.AttackerId);
            Assert.True(option.MustAttack);
            var weights = option.DefenderIds.Zip(option.RequirementsByDefender!).ToDictionary();
            Assert.Equal(1, weights[game.Alice.Id]);
            foreach (var other in game.Seats.Skip(2)) Assert.Equal(2, weights[other.Id]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(game, prompt, new DeclareAttackersCommand([])));
            var defender = seats == 2 ? game.Alice : game.Seats[2];
            var attacks = new List<CreatureAttacksEvent>();
            game.EventBus.Subscribe<CreatureAttacksEvent>(attacks.Add);
            await Submit(game, prompt, new DeclareAttackersCommand([new(host.InstanceId, defender.Id)]));
            Assert.Same(defender, Assert.Single(attacks).DefendingPlayer);
        }

        static Task<PromptDto> Next(Channel<PromptDto> channel) =>
            channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
    }
}
