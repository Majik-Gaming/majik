using System.Text.Json;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DevotionGodsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayKeepsADevotionGodAtItsThreshold(int seats)
    {
        const int seed = 7005;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var last = table.In(table.Alice, ZoneType.Hand, "Elite Vanguard");
        GameSnapshot? saved = null;
        string? fingerprint = null;
        var cast = false;

        await table.RunAsync(prompt =>
        {
            if (cast && last.IsPresentOnBattlefield && saved is null)
            {
                var heliod = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Heliod);
                Assert.True(heliod.IsEffectivelyCreature());
                fingerprint = StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
                saved = facade.SaveSnapshot();
            }
            if (cast || prompt.LegalActions?.CastableCardIds.Contains(last.InstanceId) != true) return null;
            cast = true;
            return LiveTable.Cast(last);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!,
            () => Position().Facade).WaitAsync(HangGuard.Bound);
        var restored = Assert.IsAssignableFrom<Permanent>(Assert.Single(replay.Alice.Zones.Battlefield.CardsView, card => card.Name == Heliod));
        Assert.True(restored.IsEffectivelyCreature());
        Assert.Equal(fingerprint, StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        LiveTable Position()
        {
            var seat = new Seat(Hand: ["Elite Vanguard"],
                Battlefield: [Heliod, "Glorious Anthem", "Elite Vanguard", "Plains"], Library: ["Forest", "Forest", "Forest"]);
            var position = seats == 2 ? LiveTable.Create(seat, new()) : LiveTable.Create(seat, new(), new(), new());
            position.KeepOpeningHands = true;
            return position;
        }
    }
}
