using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TreasureExileInAGameTests
{
    [Fact]
    public async Task TwoForksCanSpendDifferentTreasuresWhenAnotherSeatLeavesWithoutChangingTheParent()
    {
        using var game = Table(4, ["Forest", "Island"]);
        var source = game.Place(game.Alice, FaceBreaker);
        var treasures = new[] { game.Place(game.Alice, "Goldhound"), game.Place(game.Alice, "Goldhound") };
        for (var i = 0; i < treasures.Length; i++)
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            var fork = SandboxGame.From(game.Players, new GameRandom(42), _ => agent,
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.True(fork.State.IsComplete);
            var you = fork.State.Players[0];
            var departing = fork.State.Players[2];
            var chosen = fork.State.CardMap[treasures[i].InstanceId];
            var kept = fork.State.CardMap[treasures[1 - i].InstanceId];
            var activation = Assert.Single(fork.State.CardMap[source.InstanceId].Abilities.OfType<ActivatedAbility>());
            using (fork.Driver.Open())
            {
                // CR 800.4a. A bystander leaving before or during payment does not take either eligible Treasure.
                if (i == 0) fork.Game.Leave(departing, LeaveReason.Conceded);
                agent.QueueChoice(options =>
                {
                    if (i == 1) fork.Game.Leave(departing, LeaveReason.Conceded);
                    return [Assert.Single(options, option => ReferenceEquals(option, chosen))];
                });
                Assert.True(await fork.Driver.ActAsync(you, new PriorityAction.ActivateAbility(activation, [])));
                await fork.Driver.PriorityRoundAsync();
            }
            Assert.False(departing.IsInGame);
            Assert.Contains(chosen, you.Zones.Graveyard.CardsView);
            Assert.Contains(kept, you.Zones.Battlefield.CardsView);
            Assert.Single(you.Zones.Exile.CardsView);
        }

        Assert.True(game.Carol.IsInGame);
        Assert.All(treasures, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
        Assert.Empty(game.Alice.Zones.Exile.CardsView);
    }

    [Fact]
    public async Task CancellingTheSacrificePromptRestoresPriorityAndReplayKeepsTheLaterPermission()
    {
        const int seed = 7301;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Battlefield, FaceBreaker);
        var treasures = table.Alice.Zones.Battlefield.CardsView.Where(c => c.Name == "Goldhound").ToArray();
        var attempts = 0;
        var cancelled = false;
        GameSnapshot? snapshot = null;
        Guid offeredLand = default;
        string? state = null;
        table.CancelAt = prompt =>
        {
            if (attempts != 1 || cancelled) return false;
            Assert.Equal(table.Alice.Id, prompt.PlayerId);
            cancelled = true;
            return true;
        };

        await table.RunAsync(prompt =>
        {
            if (prompt.PlayerId != table.Alice.Id || prompt.LegalActions is not { } actions) return null;
            var offer = actions.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == source.InstanceId);
            if (attempts < 2 && offer is not null)
            {
                Assert.True(live.LiveStack.IsEmpty);
                Assert.All(treasures, treasure => Assert.Equal(ZoneType.Battlefield, treasure.Zone));
                attempts++;
                return new ActivateAbilityCommand(source.InstanceId, offer.AbilityId);
            }
            if (snapshot is null && actions.PlayableLandIds.FirstOrDefault(id =>
                    table.Alice.Zones.Exile.CardsView.Any(card => card.InstanceId == id)) is var land && land != Guid.Empty)
            {
                offeredLand = land;
                snapshot = live.SaveSnapshot();
                state = Fingerprint(live);
            }
            return null;
        });

        Assert.Empty(table.Problems);
        Assert.True(cancelled);
        Assert.Equal(2, attempts);
        Assert.Single(treasures, c => c.Zone == ZoneType.Graveyard);
        Assert.NotNull(snapshot);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = new List<PromptDto>();
        var restored = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
        using var replay = await GameFacade.FromSnapshot(restored, () => Position().Facade,
            facade => facade.SubscribePrompts(prompts.Add)).WaitAsync(HangGuard.Bound);
        Assert.Equal(state, Fingerprint(replay));
        Assert.Contains(offeredLand, prompts.Last().LegalActions!.PlayableLandIds);

        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);

        static LiveTable Position()
        {
            var scene = LiveTable.Create(
                new Seat(Battlefield: [FaceBreaker, "Goldhound", "Goldhound"], Library: ["Forest", "Forest", "Forest"]),
                new Seat(), new Seat(), new Seat());
            scene.KeepOpeningHands = true;
            scene.Seed = seed;
            return scene;
        }
    }
}
