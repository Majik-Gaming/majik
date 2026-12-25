using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>The bot's targets and "may" answers for a trigger that returns cards from its graveyard (CR 603.3d, 603.5):
/// it takes the best card, never says no to a free one, and ends a loop it could go on with for ever (CR 734.2).</summary>
public sealed class GraveyardReturnTriggersAreJudgedTests
{
    private static TestGame Table(int seats, bool engineBot = false)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        var game = seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
        game.SetAgent(game.Alice, engineBot ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1)));
        game.SetTurn(game.Alice);
        return game;
    }

    private static Card Dead(TestGame game, string name) => game.Place(game.Alice, name, ZoneType.Graveyard);

    [Theory]
    [InlineData(2, false, "Cadaver Imp", ZoneType.Hand)]
    [InlineData(4, false, "Cadaver Imp", ZoneType.Hand)]
    [InlineData(2, false, "Elvish Regrower", ZoneType.Hand)]
    [InlineData(2, true, "Cadaver Imp", ZoneType.Hand)]
    [InlineData(2, false, "Dukhara Scavenger", ZoneType.Library)]
    public async Task ItReturnsItsBestCreature(int seats, bool engineBot, string name, ZoneType to)
    {
        using var game = Table(seats, engineBot);
        Dead(game, "Llanowar Elves");
        Dead(game, "Forest");
        var angel = Dead(game, "Serra Angel");
        Dead(game, "Grizzly Bears");

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        angel.Zone.Should().Be(to);
        game.Alice.Zones.Graveyard.GetCards().Should().HaveCount(3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItTakesBothOfUpToTwo(int seats)
    {
        using var game = Table(seats);
        var (giant, bears) = (Dead(game, "Hill Giant"), Dead(game, "Grizzly Bears"));

        await game.EnterAsync(game.Alice, "Baloth Null");
        await game.ResolveAsync();

        (giant.Zone, bears.Zone).Should().Be((ZoneType.Hand, ZoneType.Hand));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItSaysYesInItsUpkeep(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Reya Dawnbringer");
        var angel = Dead(game, "Serra Angel");

        await game.BeginStepAsync(StepStateType.Upkeep);
        await game.ResolveAsync();

        angel.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 704.5j, 734.2: of two Sharuums the legend rule keeps one, and the other's entry can return the one that died.
    // Cursed Mirror enters as a copy of the Sharuum that returned it.
    [Theory]
    [InlineData(2, false, "Sharuum the Hegemon")]
    [InlineData(4, false, "Sharuum the Hegemon")]
    [InlineData(2, true, "Sharuum the Hegemon")]
    [InlineData(2, false, "Cursed Mirror")]
    [InlineData(4, false, "Cursed Mirror")]
    [InlineData(2, true, "Cursed Mirror")]
    public async Task TwoSharuumsDoNotReturnEachOtherForEver(int seats, bool engineBot, string other)
    {
        using var game = Table(seats, engineBot);
        Dead(game, other);
        var entries = 0;
        game.Services.EventBus.Subscribe<CardMovedEvent>(moved =>
        {
            if (moved.ToZone == ZoneType.Battlefield && ++entries > 30) throw new InvalidOperationException("the loop goes on");
        });

        await game.EnterAsync(game.Alice, "Sharuum the Hegemon");
        await game.ResolveAsync();

        entries.Should().BeLessThan(10);
        game.Alice.Zones.Battlefield.GetCards().Count(card => card.Name == "Sharuum the Hegemon").Should().Be(1);
    }

    // The other artifact stays; a second Sharuum would not.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItReturnsAnotherArtifactBeforeASecondLegend(int seats)
    {
        using var game = Table(seats);
        var second = Dead(game, "Sharuum the Hegemon");
        var stone = Dead(game, "Mind Stone");

        await game.EnterAsync(game.Alice, "Sharuum the Hegemon");
        await game.ResolveAsync();

        (stone.Zone, second.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Graveyard));
    }

    // CR 734.2: a sacrifice outlet and cards that bring each other back. A turn ends.
    [Theory]
    [InlineData(2, "Phyrexian Altar", "Myr Retriever", "Myr Retriever")]
    [InlineData(4, "Phyrexian Altar", "Myr Retriever", "Myr Retriever")]
    [InlineData(2, "Viscera Seer", "Myr Retriever", "Myr Retriever")]
    [InlineData(2, "Phyrexian Altar", "Teshar, Ancestor's Apostle", "Myr Retriever")]
    [InlineData(4, "Viscera Seer", "Sun Titan", "Phyrexian Metamorph")]
    public async Task ATurnWithAnOutletEnds(int seats, string outlet, string first, string second)
    {
        using var game = Table(seats);
        foreach (var name in new[] { outlet, first, second })
            ((Permanent)game.Place(game.Alice, name)).ClearSummoningSickness();
        Dead(game, "Myr Retriever");
        Dead(game, "Ornithopter");
        foreach (var land in Enumerable.Repeat("Swamp", 8)) game.Place(game.Alice, land);
        var moves = 0;
        game.Services.EventBus.Subscribe<CardMovedEvent>(moved =>
        {
            if (moved.ToZone == ZoneType.Battlefield && ++moves > 60) throw new InvalidOperationException("the loop goes on");
        });

        await game.RunTurnAsync(game.Alice);

        moves.Should().BeLessThan(30);
    }
}
