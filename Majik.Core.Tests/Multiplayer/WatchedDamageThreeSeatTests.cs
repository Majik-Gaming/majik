using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class WatchedDamageThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Master of Barbs", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Wildfire Elemental", 1, OpponentWordings.AnOpponent)]
    public async Task NoncombatDamageToEitherOpponentPumpsYourCreatures()
    {
        using var game = new TestGame(carol: new());
        var master = game.Place(game.Alice, "Master of Barbs");
        var wildfire = game.Place(game.Alice, "Wildfire Elemental");
        var dealer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);

        DamageFunnel.Deal(game.Alice, 1, dealer);
        DamageFunnel.Deal(game.Carol, 1, dealer, combat: true);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        DamageFunnel.Deal(game.Carol, 1, dealer);
        var singleHit = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        Assert.Single(singleHit, trigger => trigger.Source == master);
        Assert.Single(singleHit, trigger => trigger.Source == wildfire);
        await game.ResolveAsync();
        Assert.Equal(4, dealer.GetEffectivePower());

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Bob, 1, dealer);
            DamageFunnel.Deal(game.Carol, 1, dealer);
        }
        var simultaneousHits = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        Assert.Single(simultaneousHits, trigger => trigger.Source == master);
        Assert.Equal(2, simultaneousHits.Count(trigger => trigger.Source == wildfire));
        await game.ResolveAsync();
        Assert.Equal(7, dealer.GetEffectivePower());
    }
}
