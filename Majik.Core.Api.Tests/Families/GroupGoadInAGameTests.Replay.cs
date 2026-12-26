using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupGoadInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheHumanAttackPromptAndReplayDistinguishGoadedCreaturesFromALateEntrant(int seats)
    {
        const int seed = 125;
        var repo = EmbeddedCardRepository.Shared;
        var refused = Assert.Single(CardPlayability.RefusedIn([Decorum, "Fast Forward"], repo, seats));
        Assert.Equal("Fast Forward", refused.Name);
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => livePrompts.Writer.TryWrite(p));
        var goad = Assert.Single(live.Alice.Zones.Hand.CardsView);
        var late = Assert.Single(live.Bob.Zones.Hand.CardsView);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));

        PromptDto offered;
        while (true)
        {
            offered = await livePrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (offered.PlayerId == live.Bob.Id && offered.AttackOptions is not null) break;
            var castable = offered.LegalActions?.CastableCardIds;
            var command = castable?.Contains(goad.InstanceId) == true ? LiveTable.Cast(goad)
                : live.LiveStack.Count == 0 && live.Game.TurnNumber == 1 && castable?.Contains(late.InstanceId) == true
                    && live.Alice.Zones.Graveyard.CardsView.Contains(goad) ? LiveTable.Cast(late)
                : offered.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, offered);
            await Submit(live, offered, command);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: table => table.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (restored.AttackOptions is null || restored.PlayerId != replay.Bob.Id);

        Assert.Equal(JsonSerializer.Serialize(offered.AttackOptions), JsonSerializer.Serialize(restored.AttackOptions));
        await Declare(live, offered);
        await Declare(replay, restored);

        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var alice = new Seat(Hand: [Decorum], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]);
            var bob = new Seat(Hand: ["Spectral Sailor"], Battlefield: ["Grizzly Bears", "Hill Giant", "Island"]);
            return (seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat())).Facade;
        }

        async Task Declare(GameFacade game, PromptDto prompt)
        {
            var options = prompt.AttackOptions!;
            Assert.Equal(3, options.Count);
            Assert.Equal(seats == 2 ? 2 : 4, prompt.RequirementsToObey);
            var optional = Assert.Single(options, o => o.AttackerId == late.InstanceId);
            Assert.False(optional.MustAttack);
            var required = options.Where(o => o.AttackerId != late.InstanceId).ToArray();
            var cards = game.GetStateFor(game.Bob.Id)!.Players.Single(p => p.Id == game.Bob.Id).Battlefield.Cards;
            Assert.Null(Assert.Single(cards, c => c.InstanceId == late.InstanceId).GoaderIds);
            Assert.All(required, option =>
            {
                Assert.True(option.MustAttack);
                Assert.Equal([game.Alice.Id], Assert.Single(cards, c => c.InstanceId == option.AttackerId).GoaderIds);
                var weights = option.DefenderIds.Zip(option.RequirementsByDefender!).ToDictionary();
                Assert.Equal(1, weights[game.Alice.Id]);
                foreach (var other in game.Seats.Skip(2)) Assert.Equal(2, weights[other.Id]);
            });
            await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(game, prompt, new DeclareAttackersCommand([])));
            var defender = seats == 2 ? game.Alice : game.Seats[2];
            var attacks = new List<CreatureAttacksEvent>();
            game.EventBus.Subscribe<CreatureAttacksEvent>(attacks.Add);
            await Submit(game, prompt, new DeclareAttackersCommand([.. required.Select(o =>
                new AttackerDeclarationDto(o.AttackerId, defender.Id))]));
            Assert.Equal(2, attacks.Count);
            Assert.All(attacks, e => Assert.Same(defender, e.DefendingPlayer));
        }

        static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
    }
}
