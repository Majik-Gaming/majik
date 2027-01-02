using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class RavingOniSlaveInAGameTests
{
    // CR 603.4, 608.2d. This condition is part of the effect and is checked only as it resolves.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task EntryAndDepartureCheckForADemonAtResolution(int seats, bool demonArrivesAfterEntry)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var controller = game.Alice;
        var demon = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Demon);
        demon.Place(game, game.Bob);
        var controlled = demonArrivesAfterEntry ? null : demon.Place(game, controller);
        var source = game.Enter(controller, "Raving Oni-Slave");
        if (demonArrivesAfterEntry) controlled = demon.Place(game, controller);
        else game.Leave(controlled!, ZoneType.Exile);

        await game.ResolveAsync();
        Assert.Equal(demonArrivesAfterEntry ? 20 : 17, controller.LifeTotal);

        game.Leave(source, ZoneType.Exile);
        if (demonArrivesAfterEntry) game.Leave(controlled!, ZoneType.Exile);
        else demon.Place(game, controller);

        await game.ResolveAsync();
        Assert.All(game.Players, seat => Assert.Equal(seat == controller ? 17 : 20, seat.LifeTotal));
    }
}
