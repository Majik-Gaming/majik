using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class PermanentRiderThreeSeatTests
{
    public enum Host { Entry, Landfall, Spell }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Alchemax Slayer-Bots", 1, OpponentWordings.AnOpponent, 1, Host.Entry)]
    [ThreeSeatCase("Enterprise NX-01", 1, OpponentWordings.AnOpponent, 1, Host.Entry)]
    [ThreeSeatCase("Fractal Mascot", 2, OpponentWordings.AnOpponent, 1, Host.Entry)]
    [ThreeSeatCase("Freeze in Place", 1, OpponentWordings.AnOpponent, 3, Host.Spell)]
    [ThreeSeatCase("Frostfist Strider", 2, OpponentWordings.AnOpponent, 1, Host.Entry)]
    [ThreeSeatCase("Gilded Scuttler", 2, OpponentWordings.AnOpponent, 1, Host.Entry)]
    [ThreeSeatCase("Grappling Kraken", 1, OpponentWordings.AnOpponent, 1, Host.Landfall)]
    [ThreeSeatCase("Ice Flan", 1, OpponentWordings.AnOpponent, 1, Host.Entry)]
    [ThreeSeatCase("Referee Squad", 3, OpponentWordings.AnOpponent, 1, Host.Entry)]
    [ThreeSeatCase("Rowdy Snowballers", 1, OpponentWordings.AnOpponent, 1, Host.Entry)]
    [ThreeSeatCase("Shipwreck Patrol", 1, OpponentWordings.AnOpponent, 1, Host.Entry)]
    [ThreeSeatCase("T'Pol, Vulcan Representative", 1, OpponentWordings.AnOpponent, 2, Host.Entry)]
    [ThreeSeatCase("Tranquilize", 1, OpponentWordings.AnOpponent, 3, Host.Spell)]
    [ThreeSeatCase("Type-2 Phaser", 1, OpponentWordings.AnOpponent, 1, Host.Entry)]
    [ThreeSeatCase("Waylaying Pirates", 1, OpponentWordings.AnOpponent, 1, Host.Entry)]
    public async Task TheChosenOpponentPermanentIsTheOnlyOneTappedAndStunned(string name, int counters, Host host)
    {
        using var game = new TestGame(carol: new());
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bob = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carol = (Permanent)game.Place(game.Carol, "Hill Giant");
        game.Place(game.Alice, "Welding Jar");
        var script = game.Script(game.Alice);
        script.QueueTargets([carol]);

        if (host == Host.Spell)
        {
            game.SetTurn(game.Alice);
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, "1U");
            Assert.True(await game.CastAsync(game.Alice, spell));
        }
        else if (host == Host.Landfall)
        {
            game.Place(game.Alice, name);
            await game.EnterAsync(game.Alice, "Forest");
        }
        else await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        var request = Assert.Single(script.TargetRequestsSeen);
        Assert.Contains(bob, request.LegalCandidates);
        Assert.Contains(carol, request.LegalCandidates);
        Assert.DoesNotContain(own, request.LegalCandidates);
        Assert.True(carol.IsTapped);
        Assert.Equal(counters, carol.Counters.Count(CounterType.Stun));
        Assert.False(bob.IsTapped);
        Assert.Equal(0, bob.Counters.Count(CounterType.Stun));
        Assert.False(own.IsTapped);
        Assert.Equal(0, own.Counters.Count(CounterType.Stun));
    }
}
