using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticPlayerFactsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveAndReplayRecoverTheDrawThreshold(int seats)
    {
        const int seed = 62;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var divination = table.In(table.Alice, ZoneType.Hand, "Divination");
        var saves = new List<GameSnapshot>();
        await table.RunAsync(table.InMain(
            () => { Save(1); return LiveTable.Cast(divination); },
            () => { Save(3); return new PassPriorityCommand(); }), maxTurns: 1);

        table.Problems.Should().BeEmpty();
        saves.Should().HaveCount(2);
        for (var i = 0; i < saves.Count; i++)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saves[i], () => Position().Facade).WaitAsync(HangGuard.Bound);
            KitePower(replay).Should().Be(i == 0 ? 1 : 3);
        }

        void Save(int power)
        {
            KitePower(live).Should().Be(power);
            var json = JsonSerializer.Serialize(live.SaveSnapshot());
            saves.Add(JsonSerializer.Deserialize<GameSnapshot>(json)!);
        }

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Divination"], Battlefield: ["Eyekite", "Island", "Island", "Island"], Library: ScenarioKit.Library);
            var other = new Seat(Library: ScenarioKit.Library);
            var position = seats == 2 ? LiveTable.Create(alice, other) : LiveTable.Create(alice, other, other, other);
            position.KeepOpeningHands = true;
            return position;
        }

        static int KitePower(GameFacade facade) => facade.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Single(card => card.Name == "Eyekite").GetEffectivePower();
    }
}
