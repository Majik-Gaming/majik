using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReturnTargetsAndGroupsReplayTests
{
    [Fact]
    public async Task SavingDuringTheSecondTargetReplaysTheSameMovesToTheOwnersHands()
    {
        const int seed = 7647;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var game = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Churning Eddy");
        var creature = table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        var land = table.In(table.Bob, ZoneType.Battlefield, "Forest");
        var live = new List<(Guid Card, Guid Owner)>();
        Record(game, live);
        GameSnapshot? choosingLand = null;
        table.TargetAnswer = prompt =>
        {
            Assert.DoesNotContain(prompt.Candidates!, card => card.Name == "Shock");
            if (prompt.Candidates!.Any(card => card.InstanceId == creature.InstanceId))
            {
                Assert.DoesNotContain(prompt.Candidates!, card => card.InstanceId == land.InstanceId);
                return new ChooseTargetsCommand([creature.InstanceId]);
            }
            Assert.Contains(prompt.Candidates!, card => card.InstanceId == land.InstanceId);
            choosingLand = game.SaveSnapshot();
            return new ChooseTargetsCommand([land.InstanceId]);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        Assert.Empty(table.Problems);
        Assert.Equal(new[] { (creature.InstanceId, table.Bob.Id), (land.InstanceId, table.Bob.Id) }, live);
        using (var pending = await Replay(Assert.IsType<GameSnapshot>(choosingLand), []))
        {
            Assert.DoesNotContain(pending.Bob.Zones.Hand.GetCards(), card => card.Name is "Hill Giant" or "Forest");
            Assert.Contains(pending.Bob.Zones.Battlefield.GetCards(), card => card.InstanceId == creature.InstanceId);
            Assert.Contains(pending.Bob.Zones.Battlefield.GetCards(), card => card.InstanceId == land.InstanceId);
        }
        var replayed = new List<(Guid Card, Guid Owner)>();
        using var finished = await Replay(game.SaveSnapshot(), replayed);
        Assert.Equal(live, replayed);
        Assert.Equal(game.Bob.Zones.Hand.GetCards().Select(card => card.InstanceId),
            finished.Bob.Zones.Hand.GetCards().Select(card => card.InstanceId));

        static LiveTable Position()
        {
            var position = LiveTable.Create(new Seat(Hand: ["Churning Eddy"],
                Battlefield: ["Island", "Island", "Island", "Island"]),
                new Seat(Hand: ["Shock"], Battlefield: ["Hill Giant", "Forest"]));
            position.Seed = seed;
            position.KeepOpeningHands = true;
            return position;
        }

        static void Record(GameFacade facade, List<(Guid Card, Guid Owner)> moves) =>
            facade.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Hand)
                    moves.Add((move.Card.InstanceId, move.Card.Owner!.Id));
            });

        static async Task<GameFacade> Replay(GameSnapshot snapshot, List<(Guid Card, Guid Owner)> moves)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade, facade => Record(facade, moves)).WaitAsync(HangGuard.Bound);
        }
    }
}
