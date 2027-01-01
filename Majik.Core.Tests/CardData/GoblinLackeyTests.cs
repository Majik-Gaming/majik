using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class GoblinLackeyTests
{
    [Fact]
    public void HasItsPrintedCharacteristicsAndBattlefieldTrigger()
    {
        using var game = new TestGame();
        var lackey = Assert.IsAssignableFrom<Creature>(NamedCardFactory.Create("Goblin Lackey", game.Alice));
        Assert.Equal("Goblin Lackey", lackey.Name);
        Assert.Equal("{R}", lackey.ManaCost);
        Assert.True(lackey.HasSubtype(CardSubtype.Goblin));
        Assert.Equal(1, lackey.BasePower);
        Assert.Equal(1, lackey.BaseToughness);
        Assert.Same(game.Alice, lackey.Owner);
        Assert.Same(game.Alice, lackey.Controller);
        Assert.Equal([ZoneType.Battlefield], Assert.Single(lackey.Abilities.OfType<TriggeredAbility>()).ActiveZones);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlayerHitCanPutANoncreatureGoblinPermanentOntoTheBattlefield(bool combat)
    {
        using var game = new TestGame();
        var lackey = game.Place(game.Alice, "Goblin Lackey");
        var shenanigans = game.Place(game.Alice, "Boggart Shenanigans", ZoneType.Hand);
        var spell = game.Place(game.Alice, "Tarfire", ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var saga = game.Place(game.Alice, "The Elder Dragon War", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(options => Assert.Single(options));
        DamageFunnel.Deal(game.Bob, 1, lackey, combat);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, shenanigans.Zone);
        Assert.Equal(ZoneType.Hand, spell.Zone);
        Assert.Equal(ZoneType.Hand, bears.Zone);
        Assert.Equal(ZoneType.Hand, saga.Zone);
    }

    [Fact]
    public async Task ACreatureHitStaysQuietAndAnEmptyHandResolves()
    {
        using var game = new TestGame();
        var lackey = game.Place(game.Alice, "Goblin Lackey");
        var blocker = game.Place(game.Bob, "Grizzly Bears");

        DamageFunnel.Deal(blocker, 1, lackey, combat: true);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        DamageFunnel.Deal(game.Alice, 1, lackey);
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
    }
}
