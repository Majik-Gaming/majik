using Majik.Core.Cards;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BecomesUntappedInAGameTests
{
    private static int Named(Majik.Core.Players.Player player, string name) =>
        player.Zones.Battlefield.CardsView.Count(card => card.Name == name);

    private static void TapThenUntap(TestGame game, Majik.Core.Players.Player by, params Permanent[] permanents)
    {
        using (game.Game.EnterScope())
        {
            foreach (var permanent in permanents) Assert.True(Fx.Tap(permanent, by));
            foreach (var permanent in permanents) Assert.True(Fx.Untap(permanent));
        }
    }

    // CR 603.5, 608.2h: the payment is asked as the ability resolves, and the token comes though the source has left.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheRaidersPayOnResolutionAndNeedNotBeThere(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var raiders = (Permanent)game.Place(you, "Pheres-Band Raiders");
        game.AddMana(you, "{2}{G}");
        game.Script(you).QueueYesNo(true);

        TapThenUntap(game, you, raiders);
        game.Leave(raiders, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(1, Named(you, "Centaur Token"));
    }

    // CR 603.3d, 608.2b, 608.2c: two Macars aim at one creature. Only the exile that happens makes Gold.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MacarMakesGoldOnlyForACreatureItExiled(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var mine = (Permanent)game.Place(you, "King Macar, the Gold-Cursed");
        var theirs = (Permanent)game.Place(foe, "King Macar, the Gold-Cursed");
        var bear = (Permanent)game.Place(foe, "Grizzly Bears");
        foreach (var player in new[] { you, foe })
        {
            game.Script(player).QueueTargetChoice(request => [bear]);
            game.Script(player).QueueYesNo(true);
        }

        TapThenUntap(game, you, mine, theirs);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, bear.Zone);
        Assert.Equal(1, Named(you, "Gold Token") + Named(foe, "Gold Token"));
    }

    // CR 603.5: declined, the creature stays and no Gold is made.
    [Fact]
    public async Task MacarMayDecline()
    {
        using var game = Seats(2);
        var you = game.Alice;
        var macar = (Permanent)game.Place(you, "King Macar, the Gold-Cursed");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(you).QueueTargetChoice(request => [bear]);
        game.Script(you).QueueYesNo(false);

        TapThenUntap(game, you, macar);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(0, Named(you, "Gold Token"));
    }

    // CR 118.12, 608.2c: one discard draws one card, and a declined offer does neither.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLeopardDiscardsToDrawEachTimeItBecomesTapped(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var leopard = (Permanent)game.Place(you, "Rescue Leopard");
        game.Place(you, "Island", ZoneType.Hand);
        Library(game, you, 3);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueYesNo(false);

        using (game.Game.EnterScope()) Assert.True(Fx.Tap(leopard, you));
        await game.ResolveAsync();

        Assert.Equal("Island", Assert.Single(you.Zones.Graveyard.CardsView).Name);
        Assert.Equal("Forest", Assert.Single(you.Zones.Hand.CardsView).Name);

        using (game.Game.EnterScope())
        {
            Assert.True(Fx.Untap(leopard));
            Assert.True(Fx.Tap(leopard, you));
        }

        await game.ResolveAsync();
        Assert.Single(you.Zones.Graveyard.CardsView);
        Assert.Equal(2, you.Zones.Library.CardsView.Count);
    }

    // CR 701.20, 120.3: the card goes to hand and its mana value is lost. An empty library gives and costs nothing.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PainSeerPaysTheManaValueOfTheCardItTakes(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var seer = (Permanent)game.Place(you, "Pain Seer");
        game.Place(you, "Grizzly Bears", ZoneType.Library);

        TapThenUntap(game, you, seer);
        await game.ResolveAsync();

        Assert.Equal("Grizzly Bears", Assert.Single(you.Zones.Hand.CardsView).Name);
        Assert.Equal(18, you.LifeTotal);

        TapThenUntap(game, you, seer);
        await game.ResolveAsync();

        Assert.Equal(18, you.LifeTotal);
        Assert.Single(you.Zones.Hand.CardsView);
    }

    // CR 800.4a: the untapped permanent's controller has left before the Orb's ability resolves. Nobody else mills.
    [Fact]
    public async Task TheOrbMillsNobodyForAPlayerWhoHasLeft()
    {
        using var game = Seats(4);
        var you = game.Alice;
        game.Place(you, "Mesmeric Orb");
        var theirs = (Permanent)game.Place(game.Bob, "Forest");
        foreach (var seat in game.Players) Library(game, seat, 5);

        TapThenUntap(game, game.Bob, theirs);
        using (game.Game.EnterScope()) game.Bob.LoseLife(20);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        Assert.All(game.Players.Where(seat => seat != game.Bob), seat =>
        {
            Assert.Empty(seat.Zones.Graveyard.CardsView);
            Assert.Equal(5, seat.Zones.Library.CardsView.Count);
        });
    }
}
