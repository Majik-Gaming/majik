using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both bots aim a designation where it helps them (CR 701.15b, 701.60c).</summary>
public sealed class DesignationBotChoiceTests
{
    private static TestGame Table(int seats, bool desktop)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        var game = seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
        game.SetAgent(game.Alice, desktop
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 7, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        game.SetTurn(game.Alice);
        return game;
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var creature = (Permanent)game.Place(player, name);
        creature.ClearSummoningSickness();
        return creature;
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AGoadingAuraNeedsAThirdPlayerToGoOnAnOpponentsCreature(int seats, bool desktop)
    {
        using var game = Table(seats, desktop);
        var ours = Ready(game, game.Alice, "Hill Giant");
        var theirs = Ready(game, game.Bob, "Colossal Dreadmaw");
        var aura = (Permanent)game.Place(game.Alice, "Incriminating Impetus", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        await game.ResolveAsync();
        Assert.Same(seats == 2 ? ours : theirs, aura.AttachedTo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMandatoryGroupGoadDoesNotForceTheBotsOwnCreatures(bool desktop)
    {
        using var game = Table(2, desktop);
        var rager = Ready(game, game.Alice, "Geode Rager");
        var theirs = Ready(game, game.Bob, "Colossal Dreadmaw");
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.False(game.Game.IsGoadedBy(game.Alice, rager));
        Assert.True(game.Game.IsGoadedBy(game.Alice, theirs));
    }

    [Theory]
    [InlineData("Taunt from the Rampart", "3RW", false)]
    [InlineData("Taunt from the Rampart", "3RW", true)]
    [InlineData("Coronation of Chaos", "2R", false)]
    [InlineData("Coronation of Chaos", "2R", true)]
    public async Task AGoadSpellWaitsForACreatureToGoad(string name, string mana, bool desktop)
    {
        using var game = Table(4, desktop);
        Ready(game, game.Alice, "Hill Giant");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, spell.Zone);
        var theirs = Ready(game, game.Bob, "Colossal Dreadmaw");
        game.AddMana(game.Alice, mana);
        await game.ResolveAsync();
        Assert.True(game.Game.IsGoadedBy(game.Alice, theirs));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(20, false)]
    [InlineData(20, true)]
    public async Task ABlockerTheBotNeedsAtHomeIsNotSuspected(int life, bool desktop)
    {
        using var game = Table(2, desktop);
        game.Alice.LifeTotal = life;
        var ours = Ready(game, game.Alice, "Craw Wurm");
        Ready(game, game.Bob, "Craw Wurm");
        Ready(game, game.Bob, "Hill Giant");
        game.Enter(game.Alice, "Clandestine Meddler");
        await game.ResolveAsync();
        Assert.Equal(life == 20, ours.IsSuspected);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(20, false)]
    [InlineData(20, true)]
    public async Task ABlockerThatStopsTheLastAttackIsSuspectedDespiteItsPower(int life, bool desktop)
    {
        using var game = Table(2, desktop);
        game.Bob.LifeTotal = life;
        Ready(game, game.Alice, "Craw Wurm");
        var theirs = Ready(game, game.Bob, "Ball Lightning");
        game.Leave(game.Place(game.Alice, "Absolving Lammasu"), ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(life == 5, theirs.IsSuspected);
    }
}
