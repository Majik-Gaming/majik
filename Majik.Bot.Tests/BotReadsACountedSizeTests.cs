using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 208.2a, 613.4a — the bot attacks, blocks and aims by the size a creature's own count gives it now, not by the
/// numbers it prints. Real games, the bot choosing; only the cards in the graveyards differ.</summary>
public sealed class BotReadsACountedSizeTests
{
    private static readonly string[] Types = ["Mountain", "Giant Growth", "Sol Ring", "Divination", "Grizzly Bears"];

    // Tarmogoyf is types/types+1.
    private static TestGame Table(string strategy, int types)
    {
        static TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Mountain", 10)]);
        var game = new TestGame(Seat(), Seat());
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
        foreach (var name in Types.Take(types)) game.Place(game.Bob, name, ZoneType.Graveyard);
        return game;
    }

    [Theory]
    [InlineData("heuristic", 5, 15)]
    [InlineData("heuristic", 1, 20)]
    [InlineData("mcts", 5, 15)]
    [InlineData("mcts", 1, 20)]
    public async Task ItAttacksPastABlockerOnlyWhenTheCountIsLarge(string strategy, int types, int bobsLife)
    {
        using var game = Table(strategy, types);
        var goyf = (Creature)game.Place(game.Alice, "Tarmogoyf");
        goyf.ClearSummoningSickness();
        game.Place(game.Bob, "Hill Giant");

        await game.RunTurnAsync(game.Alice);

        game.Bob.LifeTotal.Should().Be(bobsLife);
    }

    [Theory]
    [InlineData("heuristic", 4, ZoneType.Graveyard, 20)]
    [InlineData("heuristic", 1, ZoneType.Battlefield, 17)]
    [InlineData("mcts", 4, ZoneType.Graveyard, 20)]
    public async Task ItBlocksWhenTheCountWinsTheFight(string strategy, int types, ZoneType attackerEnds, int alicesLife)
    {
        using var game = Table(strategy, types);
        var goyf = (Creature)game.Place(game.Alice, "Tarmogoyf");
        var giant = (Creature)game.Place(game.Bob, "Hill Giant");
        giant.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(giant, game.Alice)]));

        await game.RunTurnAsync(game.Bob);

        giant.Zone.Should().Be(attackerEnds);
        game.Alice.LifeTotal.Should().Be(alicesLife);
        goyf.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("heuristic", false)]
    [InlineData("heuristic", true)]
    [InlineData("mcts", false)]
    [InlineData("mcts", true)]
    public async Task ItAimsAtTheCreatureLethalOnTheCurrentOpposingBoard(string strategy, bool anotherOpponent)
    {
        static TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Mountain", 10)]);
        using var game = new TestGame(Seat(), Seat(), Seat(), dave: Seat(), playersGame: true);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
        var scourge = (Creature)game.Place(game.Bob, "Scourge of Geier Reach");
        var bears = (Creature)game.Place(game.Bob, "Grizzly Bears");
        if (anotherOpponent) game.Place(game.Game.PlayersAsSetUp[3], "Wall of Stone");

        game.Enter(game.Alice, "Flametongue Kavu");
        await game.ResolveAsync();

        (anotherOpponent ? bears : scourge).Zone.Should().Be(ZoneType.Graveyard);
        (anotherOpponent ? scourge : bears).Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("heuristic", 3, true)] // 3/4: 4 damage kills it
    [InlineData("heuristic", 4, false)] // 4/5: it does not, and the Bears die
    [InlineData("mcts", 3, true)]
    [InlineData("mcts", 4, false)]
    public async Task ItAimsDamageAtTheCountedCreatureOnlyWhenThatKillsIt(string strategy, int types, bool goyfDies)
    {
        using var game = Table(strategy, types);
        var goyf = (Creature)game.Place(game.Bob, "Tarmogoyf");
        var bears = (Creature)game.Place(game.Bob, "Grizzly Bears");

        game.Enter(game.Alice, "Flametongue Kavu");
        await game.ResolveAsync();

        (goyfDies ? goyf : bears).Zone.Should().Be(ZoneType.Graveyard);
        (goyfDies ? bears : goyf).Zone.Should().Be(ZoneType.Battlefield);
    }
}
