using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EnteredThisTurnInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CastingAndPlayingALandRemainEntriesAfterSavingInTheSameTurn(int seats)
    {
        const int seed = 39;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var land = table.In(table.Alice, ZoneType.Hand, "Plains");
        var spell = table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        GameSnapshot? saved = null;
        await table.RunAsync(prompt =>
        {
            if (prompt.PlayerId != table.Alice.Id || prompt.LegalActions is not { } legal) return null;
            if (legal.PlayableLandIds.Contains(land.InstanceId)) return new PlayLandCommand(land.InstanceId);
            if (legal.CastableCardIds.Contains(spell.InstanceId)) return LiveTable.Cast(spell);
            if (land.Zone != ZoneType.Battlefield || spell.Zone != ZoneType.Battlefield || saved is not null) return null;
            CheckEntries(live);
            saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
            return null;
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        CheckEntries(replay);

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Plains", "Grizzly Bears"], Battlefield: ["Forest", "Forest", "Hill Giant"]);
            var position = seats == 2 ? LiveTable.Create(alice, new Seat())
                : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            position.KeepOpeningHands = true;
            position.Seed = seed;
            return position;
        }

        static void CheckEntries(GameFacade game)
        {
            var ledger = game.Game.Services.TurnState;
            var battlefield = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>();
            Assert.Equal(new[] { "Grizzly Bears", "Plains" }, battlefield.Where(ledger.DidEnterThisTurn)
                .Select(card => card.Name).Order(StringComparer.Ordinal));
        }
    }
}
