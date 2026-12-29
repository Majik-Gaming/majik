using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CounterPlacementThreeSeatTests
{
    // CR 102.2, 603.10a, 700.4. Either opponent's nontoken creature can make the ability trigger.
    [Fact]
    [ThreeSeatProof("Fire Nation Sentinels", 1, OpponentWordings.AnOpponent)]
    public async Task EveryOpponentsNontokenDeathGrowsTheControllersCreatures()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var sentinels = (Permanent)game.Place(you, "Fire Nation Sentinels");
        var survivor = (Permanent)game.Place(you, "Hill Giant");
        var opposingSurvivor = (Permanent)game.Place(game.Carol, "Hill Giant");
        var yourVictim = game.Place(you, "Grizzly Bears");
        var token = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        token.IsToken = true;
        game.Leave(yourVictim, ZoneType.Graveyard);
        game.Leave(token, ZoneType.Graveyard);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        foreach (var foe in new[] { game.Bob, game.Carol })
        {
            game.Leave(game.Place(foe, "Grizzly Bears"), ZoneType.Graveyard);
            Assert.Equal(1, game.Services.Triggers.PendingCount);
            await game.ResolveAsync();
        }

        Assert.Equal(2, Count(sentinels));
        Assert.Equal(2, Count(survivor));
        Assert.Equal(0, Count(opposingSurvivor));
    }

    // CR 102.2, 603.5. The controller makes the optional choice after either opponent casts a matching spell.
    [Fact]
    [ThreeSeatProof("Mold Adder", 1, OpponentWordings.AnOpponent)]
    public async Task EachOpponentsMatchingSpellOffersTheControllerAChoice()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var adder = (Permanent)game.Place(you, "Mold Adder");

        async Task Cast(Player caster, string name, string mana)
        {
            game.SetTurn(caster);
            game.AddMana(caster, mana);
            Assert.True(await game.CastAsync(caster, game.Place(caster, name, ZoneType.Hand)));
            await game.ResolveAsync();
        }

        await Cast(you, "Wind Drake", "2U");
        await Cast(game.Bob, "Grizzly Bears", "1G");
        Assert.Empty(game.Script(you).YesNoAsked);
        game.Script(you).QueueYesNo(true);
        await Cast(game.Bob, "Wind Drake", "2U");
        Assert.Equal(1, Count(adder));
        game.Script(you).QueueYesNo(false);
        await Cast(game.Carol, "Child of Night", "1B");
        Assert.Equal(1, Count(adder));
        Assert.Equal(2, game.Script(you).YesNoAsked.Count);
        Assert.Empty(game.Script(game.Bob).YesNoAsked);
        Assert.Empty(game.Script(game.Carol).YesNoAsked);
    }

    private static int Count(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);
}
