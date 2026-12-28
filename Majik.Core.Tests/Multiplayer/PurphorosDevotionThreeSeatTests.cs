using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class PurphorosDevotionThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Purphoros, God of the Forge", 3, OpponentWordings.EachOpponent)]
    public async Task PurphorosDamagesEveryOpponentWhileHeIsAnEnchantment()
    {
        using var game = new TestGame(carol: new());
        var purphoros = (Permanent)game.Place(game.Alice, "Purphoros, God of the Forge");
        Assert.False(purphoros.IsEffectivelyCreature());

        var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{G}");
        Assert.True(await game.CastAsync(game.Alice, creature));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
    }
}
