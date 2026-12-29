using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeRecipientGames
{
    [Fact]
    public async Task EntryAndTapTriggersReadTheLandsControllerAtTheEvent()
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var you = game.Alice;
        var foe = game.Players.Last();
        var angel = game.Place(you, "Shattered Angel");
        var leech = game.Place(you, "Thoughtleech");
        var changes = game.Record<LifeChangedEvent>();
        var ownedByYou = (Permanent)game.Place(you, "Island", ZoneType.Hand);
        var ownedByFoe = (Permanent)game.Place(foe, "Island", ZoneType.Hand);
        game.Script(you).QueueYesNo(true);

        game.MoveOntoBattlefield(foe, ownedByYou);
        game.MoveOntoBattlefield(you, ownedByFoe);
        await game.ResolveAsync();
        Assert.Same(you, ownedByYou.Owner);
        Assert.Same(foe, ownedByYou.Controller);
        Assert.Equal(3, Assert.Single(changes).NewLife - changes[0].PreviousLife);

        game.Script(you).QueueYesNo(true);
        using (game.Game.EnterScope())
        {
            Assert.True(Fx.Tap(ownedByFoe, foe));
            Assert.True(Fx.Tap(ownedByYou, you));
        }
        await game.ResolveAsync();

        Assert.Equal(2, changes.Count);
        Assert.All(changes, change => Assert.Same(you, change.Player));
        Assert.Equal(1, changes[1].NewLife - changes[1].PreviousLife);
        Assert.True(angel.IsPresentOnBattlefield && leech.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RenewedFaithDrawsOnCyclingAfterDecliningTheGainAndGivesSixWhenCast(int seats)
    {
        const string name = "Renewed Faith";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: ReadCard(name));
        var you = game.Alice;
        var top = game.Place(you, "Forest", ZoneType.Library);
        var cycler = (Card)game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, "1W");
        game.Script(you).QueueYesNo(false);
        var changes = game.Record<LifeChangedEvent>();

        Assert.True(await game.ActivateAsync(you, SelfCyclingInAGameTests.Cycling(cycler)));
        await game.ResolveAsync();
        Assert.Same(top, Assert.Single(you.Zones.Hand.CardsView));
        Assert.Empty(changes);

        await ScenarioKit.Cast(game, you, name, "2W");
        await game.ResolveAsync();
        var gain = Assert.Single(changes);
        Assert.Equal(6, gain.NewLife - gain.PreviousLife);
    }
}
