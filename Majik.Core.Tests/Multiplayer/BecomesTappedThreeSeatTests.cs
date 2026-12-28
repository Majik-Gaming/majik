using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Primitives;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class BecomesTappedThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Gideon's Avenger", 1, OpponentWordings.AnOpponent, "Grizzly Bears", 0, 2)]
    [ThreeSeatCase("Lifeblood", 1, OpponentWordings.AnOpponent, "Mountain", 2, 0)]
    [ThreeSeatCase("Lifetap", 1, OpponentWordings.AnOpponent, "Forest", 2, 0)]
    public async Task TapsByEitherOpponentCountAndYourOwnDoesNot(string name, string subject, int life, int counters)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        var yours = (Permanent)game.Place(game.Alice, subject);
        var bobs = (Permanent)game.Place(game.Bob, subject);
        var carols = (Permanent)game.Place(game.Carol, subject);
        using (game.Game.EnterScope())
        {
            Fx.Tap(yours, game.Bob);
            Assert.Equal(0, game.Services.Triggers.PendingCount);
            Fx.Tap(bobs, game.Alice);
            Fx.Tap(carols, game.Alice);
            Assert.Equal(2, game.Services.Triggers.PendingCount);
        }

        await game.ResolveAsync();
        Assert.Equal(20 + life, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Equal(counters, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [ThreeSeatCase("Badgey, Malicious Glitch", 1, OpponentWordings.EachOpponent, 21)]
    [ThreeSeatCase("Night Market Lookout", 1, OpponentWordings.EachOpponent, 21)]
    [ThreeSeatCase("Spireside Infiltrator", 1, OpponentWordings.EachOpponent, 20)]
    public async Task OneTapReachesBothOpponents(string name, int life)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        using (game.Game.EnterScope()) Fx.Tap(source, game.Carol);
        Assert.Equal(1, game.Services.Triggers.PendingCount);

        await game.ResolveAsync();
        Assert.Equal(life, game.Alice.LifeTotal);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(19, game.Carol.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Wanderwine Distracter", 1, OpponentWordings.AnOpponent)]
    public async Task ACreatureOfEitherOpponentIsLegalAndOnlyTheChosenOneChanges()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, "Wanderwine Distracter");
        var yours = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bobs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carols = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var script = game.Script(game.Alice);
        script.QueueTargets([carols]);
        using (game.Game.EnterScope()) Fx.Tap(source, game.Bob);

        await game.ResolveAsync();
        var legal = Assert.Single(script.TargetRequestsSeen).LegalCandidates;
        Assert.Equal(2, legal.Count);
        Assert.Contains(bobs, legal);
        Assert.Contains(carols, legal);
        Assert.Equal(2, yours.GetEffectivePower());
        Assert.Equal(2, bobs.GetEffectivePower());
        Assert.Equal(-1, carols.GetEffectivePower());
    }
}
