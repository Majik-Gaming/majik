using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class QuotedTokenThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Lassoed by the Law", 1, OpponentWordings.AnOpponent)]
    public async Task LassoCanExileTheThirdSeatsPermanentUntilItLeaves()
    {
        using var game = new TestGame(carol: new());
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var second = game.Place(game.Bob, "Grizzly Bears");
        var third = game.Place(game.Carol, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([third]);

        var lasso = game.Enter(game.Alice, "Lassoed by the Law");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, third.Zone);
        Assert.Equal(ZoneType.Battlefield, mine.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);

        game.Leave(lasso, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, third.Zone);
        Assert.Same(game.Carol, third.Controller);
    }

    [Theory]
    [ThreeSeatCase("Mysidian Elder", 1, OpponentWordings.EachOpponent, false)]
    [ThreeSeatCase("Queen Brahne", 2, OpponentWordings.EachOpponent, true)]
    public async Task AStolenWizardDamagesEachOfItsNewControllersOpponents(string name, bool attack)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var source = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();
        if (attack)
        {
            source.ClearSummoningSickness();
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
            await game.RunTurnAsync(game.Alice);
        }

        var wizard = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        game.Services.Effects.Register(ControlEffects.Gain(wizard, game.Bob));
        game.SetTurn(game.Bob);
        var spell = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        var aliceLife = game.Alice.LifeTotal;
        var bobLife = game.Bob.LifeTotal;
        var carolLife = game.Carol.LifeTotal;

        Assert.True(await game.CastAsync(game.Bob, spell, source));
        var leaving = game.Players[3];
        var leavingLife = leaving.LifeTotal;
        var concession = game.Game.ConcedeWhenNextChecked(leaving);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        Assert.True(leaving.HasLost);
        Assert.Equal(leavingLife, leaving.LifeTotal);
        Assert.Equal(aliceLife - 1, game.Alice.LifeTotal);
        Assert.Equal(bobLife, game.Bob.LifeTotal);
        Assert.Equal(carolLife - 1, game.Carol.LifeTotal);
    }
}
