using Majik.Core.Cards;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 603.2e, 701.26b: abilities that trigger when a permanent becomes untapped, with whole cards.</summary>
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("three prices that tap a creature, each paid with the same creature")]
public sealed partial class BecomesUntappedInAGameTests
{
    private static TestGame Seats(int seats) => seats == 2 ? new() : new(carol: new(), dave: new());

    private static void Library(TestGame game, Majik.Core.Players.Player player, int cards)
    {
        for (var i = 0; i < cards; i++) game.Place(player, "Forest", ZoneType.Library);
    }

    // CR 502.3, 502.4, 503.1a: the untap step untaps everything at once and the abilities wait for the upkeep.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheOrbMillsOnceForEachPermanentTheUntapStepUntaps(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        game.Place(you, "Mesmeric Orb");
        var lands = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(you, "Forest")).ToArray();
        var standing = (Permanent)game.Place(you, "Forest");
        var other = (Permanent)game.Place(game.Bob, "Forest");
        foreach (var seat in game.Players) Library(game, seat, 10);
        using (game.Game.EnterScope())
        {
            foreach (var land in lands) Assert.True(Fx.Tap(land, you));
            Assert.True(Fx.Tap(other, you));
        }

        await game.RunTurnAsync(you);

        // Three lands, one card each. The draw of the turn takes one more, and Bob's land stayed tapped.
        Assert.Equal(3, you.Zones.Graveyard.CardsView.Count);
        Assert.Equal(6, you.Zones.Library.CardsView.Count);
        Assert.All(game.Players.Where(seat => seat != you), seat => Assert.Empty(seat.Zones.Graveyard.CardsView));
        Assert.False(standing.IsTapped);
        Assert.True(other.IsTapped);
    }

    // CR 603.2e, 122.1d: an untap of an untapped permanent and one a stun counter replaces are no event.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyARealUntapFires(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players.Last(seat => seat != you);
        var source = (Permanent)game.Place(you, "Oreskos Sun Guide");
        var stunned = (Permanent)game.Place(you, "Oreskos Sun Guide");
        using (game.Game.EnterScope())
        {
            Assert.False(Fx.Untap(source));
            stunned.Tap(foe);
            stunned.Counters.Add(Majik.Core.Counters.CounterType.Stun, 1);
            Assert.False(Fx.Untap(stunned));
        }

        await game.ResolveAsync();
        Assert.Equal(20, you.LifeTotal);

        using (game.Game.EnterScope())
        {
            Assert.True(Fx.Tap(source, foe));
            Assert.True(Fx.Untap(source));
        }

        await game.ResolveAsync();
        Assert.Equal(22, you.LifeTotal);
        Assert.Equal(20, foe.LifeTotal);
    }
}
