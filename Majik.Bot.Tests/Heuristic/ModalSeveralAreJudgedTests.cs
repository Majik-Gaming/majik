using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

public sealed class ModalSeveralAreJudgedTests
{
    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static IPlayerAgent Bot(TestGame game, bool client) => client
        ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
        : new HeuristicBotAgent();

    [Theory]
    [InlineData(2, true, true)]
    [InlineData(3, true, false)]
    [InlineData(4, true, true)]
    [InlineData(2, false, false)]
    [InlineData(3, false, true)]
    [InlineData(4, false, false)]
    public async Task TheBotAddsAnOptionalModeOnlyWhenItHelps(int seats, bool takeArtifact, bool client)
    {
        using var game = Table(seats);
        var ring = game.Place(takeArtifact ? game.Bob : game.Alice, "Sol Ring");
        var anthem = game.Place(game.Players[^1], "Glorious Anthem");
        var spell = game.Place(game.Alice, "Crush Contraband", ZoneType.Hand);
        game.AddMana(game.Alice, "3W");
        game.SetAgent(game.Alice, Bot(game, client));

        Assert.False(EmptySpellRule.DoesNothing(game.Context(game.Alice), game.Alice, spell, free: false));
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, anthem.Zone);
        Assert.Equal(takeArtifact ? ZoneType.Exile : ZoneType.Battlefield, ring.Zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public async Task AustereCommandDoesNotCountTheSameArtifactCreaturesTwice(int seats, bool client)
    {
        using var game = Table(seats);
        var thopters = Enumerable.Range(0, 5).Select(i =>
            game.Place(game.Players[1 + i % (seats - 1)], "Ornithopter")).ToList();
        var rival = game.Place(game.Players[^1], "Hill Giant");
        var own = game.Place(game.Alice, "Wall of Wood");
        var spell = game.Place(game.Alice, "Austere Command", ZoneType.Hand);
        game.AddMana(game.Alice, "4WW");
        game.SetAgent(game.Alice, Bot(game, client));

        Assert.False(EmptySpellRule.DoesNothing(game.Context(game.Alice), game.Alice, spell, free: false));
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.All(thopters, thopter => Assert.Equal(ZoneType.Graveyard, thopter.Zone));
        Assert.Equal(ZoneType.Graveyard, rival.Zone);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
    }

    [Theory]
    [InlineData("Silumgar's Command", "3UB", "Opt", "U", false, true)]
    [InlineData("Silumgar's Command", "3UB", "Opt", "U", false, false)]
    [InlineData("Silumgar's Command", "3UB", "Inspiration", "3U", true, true)]
    [InlineData("Silumgar's Command", "3UB", "Inspiration", "3U", true, false)]
    [InlineData("Cryptic Command", "1UUU", "Opt", "U", false, true)]
    [InlineData("Cryptic Command", "1UUU", "Opt", "U", false, false)]
    [InlineData("Cryptic Command", "1UUU", "Inspiration", "3U", true, true)]
    [InlineData("Cryptic Command", "1UUU", "Inspiration", "3U", true, false)]
    public async Task ADearSpellIsCounteredBeforeWhatTheOtherModesDo(string name, string cost, string foes, string mana,
        bool counters, bool client)
    {
        using var game = Table(2);
        for (var i = 0; i < 4; i++) ((Permanent)game.Place(game.Bob, "Hill Giant")).ClearSummoningSickness();
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Forest", ZoneType.Library);
        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat);
        var threat = game.Place(game.Bob, foes, ZoneType.Hand);
        game.AddMana(game.Bob, mana);
        Assert.True(await game.CastAsync(game.Bob, threat, foes == "Opt" ? [] : [game.Bob]));
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, cost);
        game.SetAgent(game.Alice, Bot(game, client));
        var countered = game.Record<SpellCounteredEvent>();
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(counters ? 1 : 0, countered.Count);
    }

    [Fact]
    public async Task AustereCommandValuesOnlyPermanentsItsDestructionCanTake()
    {
        using var game = Table(4);
        var myrs = Enumerable.Range(0, 5).Select(_ => game.Place(game.Bob, "Darksteel Myr")).ToList();
        var giant = game.Place(game.Carol!, "Hill Giant");
        var anthem = game.Place(game.Players[^1], "Glorious Anthem");
        var spell = game.Place(game.Alice, "Austere Command", ZoneType.Hand);
        game.AddMana(game.Alice, "4WW");
        game.SetAgent(game.Alice, Bot(game, client: true));

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Graveyard, ZoneType.Graveyard), (giant.Zone, anthem.Zone));
        Assert.All(myrs, myr => Assert.Equal(ZoneType.Battlefield, myr.Zone));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AustereCommandIsHeldWhenARequiredSecondModeCostsMoreThanTheFirstGains(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Players[^1], "Grizzly Bears");
        for (var i = 0; i < 2; i++)
        {
            game.Place(game.Alice, "Sol Ring");
            game.Place(game.Alice, "Glorious Anthem");
            game.Place(game.Alice, "Craw Wurm");
        }
        var spell = game.Place(game.Alice, "Austere Command", ZoneType.Hand);
        game.AddMana(game.Alice, "4WW");
        var context = game.Context(game.Alice);

        Assert.True(EmptySpellRule.DoesNothing(context, game.Alice, spell, free: false));
        Assert.False(((ICastJudgingAgent)Bot(game, client: false)).WouldCast(context, spell));
    }
}
