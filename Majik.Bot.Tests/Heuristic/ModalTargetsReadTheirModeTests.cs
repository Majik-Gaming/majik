using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>A mode's targets are the mode's own (CR 700.2c): what another mode of the spell does, a draw above all, says
/// nothing about whom to name for this one. In real games, for both bots.</summary>
[Trait("NotAGuard", "plays real games")]
public sealed class ModalTargetsReadTheirModeTests
{
    private const string Command = "Prismari Command";

    private static TestGame Table(int seats, bool client, int library = 12)
    {
        static TestSeat Seat(int cards) => new(Deck: [.. Enumerable.Repeat("Forest", cards)]);
        var game = new TestGame(Seat(library), Seat(12), seats > 2 ? Seat(12) : null, dave: seats > 3 ? Seat(12) : null);
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        return game;
    }

    private static IPlayerAgent Bot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
        : new HeuristicBotAgent();

    private static int[] Treasures(TestGame game) =>
        [.. game.Players.Select(p => p.Zones.Battlefield.CardsView.Count(card => card.Name == "Treasure Token"))];

    private static async Task Cast(TestGame game, string name, string mana)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
    }

    [Theory]
    [InlineData(2, true, 12)]
    [InlineData(4, true, 12)]
    [InlineData(2, true, 1)]
    [InlineData(2, false, 12)]
    [InlineData(4, false, 12)]
    public async Task DamageGoesToAnOpponentAndTheTreasureToTheBot(int seats, bool client, int library)
    {
        using var game = Table(seats, client, library);

        await Cast(game, Command, "1UR");

        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(18, game.Players.Skip(1).Min(player => player.LifeTotal));
        Assert.Equal([1, .. Enumerable.Repeat(0, seats - 1)], Treasures(game));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task DamageAndDestructionBothHurtAnOpponent(int seats, bool client)
    {
        using var game = Table(seats, client);
        game.Place(game.Alice, "Sol Ring");
        game.Place(game.Alice, "Hill Giant");
        var ring = game.Place(game.Players[^1], "Sol Ring");
        // A creature the damage can kill makes that mode worth more than a Treasure.
        var bears = game.Place(game.Players[^1], "Grizzly Bears");

        await Cast(game, Command, "1UR");

        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, ring.Zone);
        Assert.True(bears.Zone == ZoneType.Graveyard || game.Players.Skip(1).Any(player => player.LifeTotal == 18));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task WhereNoOpponentCanBeNamedTheBotLootsAndKeepsTheTreasure(int seats, bool client)
    {
        using var game = Table(seats, client);
        foreach (var opponent in game.Players.Skip(1)) game.Place(opponent, "Leyline of Sanctity");

        await Cast(game, Command, "1UR");

        Assert.Equal(10, game.Alice.Zones.Library.Count);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal([1, .. Enumerable.Repeat(0, seats - 1)], Treasures(game));
    }

    // CR 707.10c: the copy's controller moves the token to its own side and leaves the rest.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopysTreasureIsTakenByItsController(int seats)
    {
        using var game = Table(seats, client: true);
        var spell = game.Place(game.Alice, Command, ZoneType.Hand);
        game.AddMana(game.Alice, "1UR");
        Assert.True(await game.CastAsync(game.Alice, spell));
        var twincast = game.Place(game.Bob, "Twincast", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        Assert.True(await game.CastAsync(game.Bob, twincast, game.Services.Stack.Top!));
        game.SetAgent(game.Bob, Bot(game.Bob, client: true));

        await game.ResolveAsync();

        Assert.Equal([1, 1, .. Enumerable.Repeat(0, seats - 2)], Treasures(game));
        Assert.Equal(20 - 2, Math.Min(game.Bob.LifeTotal, game.Players[^1].LifeTotal));
    }
}
