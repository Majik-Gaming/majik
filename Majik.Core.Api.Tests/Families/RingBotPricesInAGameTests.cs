using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.RingTemptationGames;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What both bots give up for a temptation and for what it brings.</summary>
public sealed class RingBotPricesInAGameTests
{
    [Theory]
    [InlineData(true, 20, 3, 9, 18)]
    [InlineData(false, 20, 3, 9, 18)]
    [InlineData(true, 20, 0, 9, 20)]
    [InlineData(false, 20, 0, 9, 20)]
    [InlineData(true, 2, 3, 9, 2)]
    [InlineData(false, 2, 3, 9, 2)]
    // The opponent loses at their next draw, which a bot that is at 0 life doesn't see (CR 704.5a).
    [InlineData(true, 2, 3, 0, 2)]
    [InlineData(false, 2, 3, 0, 2)]
    public async Task ABotPaysLifeForACardOnlyWhenItLives(bool engine, int life, int library, int opposingLibrary, int after)
    {
        using var game = new TestGame();
        var you = game.Alice;
        for (var i = 0; i < library; i++) game.Place(you, "Island", ZoneType.Library);
        for (var i = 0; i < opposingLibrary; i++) game.Place(game.Bob, "Island", ZoneType.Library);
        game.Place(you, "Call of the Ring");
        game.Place(you, "Grizzly Bears");
        you.SetLifeTotal(life);
        game.SetAgent(you, Bot(you, engine));

        await Tempt(game, you);
        await game.ResolveAsync();

        Assert.Equal(after, you.LifeTotal);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 4)]
    [InlineData(false, 4)]
    public async Task ABotKeepsBoromirRatherThanSacrificingItForATemptation(bool engine, int before)
    {
        using var game = Table();
        var you = game.Alice;
        game.SetAgent(you, Bot(you, engine));
        var boromir = game.Place(you, "Boromir, Warden of the Tower");
        game.Place(you, "Grizzly Bears");
        for (var i = 0; i < before; i++) await Tempt(game, you);

        await game.RunTurnAsync(you);
        await game.RunTurnAsync(game.Bob, 3);

        Assert.Equal(ZoneType.Battlefield, boromir.Zone);
        Assert.Equal(before, you.Ring?.TemptCount ?? 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABotSacrificesABoromirThatIsLeavingAnyway(bool engine)
    {
        using var game = Table();
        var you = game.Alice;
        var boromir = game.Place(you, "Boromir, Warden of the Tower");
        var bear = game.Place(you, "Grizzly Bears");
        game.SetTurn(game.Bob);
        game.SetAgent(you, Bot(you, engine));

        await ScenarioKit.Cast(game, game.Bob, "Doom Blade", "1B", boromir);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, boromir.Zone);
        Assert.Same(bear, you.Ring?.RingBearer);
    }

    private static TestGame Table()
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Wastes", 9)]);
        return new TestGame(Seat(), Seat(), seed: 527);
    }

    private static IPlayerAgent Bot(Player seat, bool engine) =>
        engine ? new HeuristicBotAgent() : new BotPlayerAgent(seat, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183));
}
