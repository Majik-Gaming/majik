using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// The search bot's simulated seat answers what a cast asks of it as the real
/// seat does. Answering with the first legal candidate, often its own creature,
/// made a creature that damages on entry look like a loss, so the bot held it.
/// Real games with 40-card libraries: with a two-card library the search has
/// already won by the opponent's next draw.
/// </summary>
public sealed class SearchBotChoosesInItsSearchInAGameTests
{
    private static readonly string[] Library = [.. Enumerable.Repeat("Mountain", 40)];

    // The other creature card in hand is what the bot cast instead: in its search
    // the entry damage hit its own creature, the first legal candidate.
    [Theory]
    [InlineData("Flametongue Kavu", 4, "Craw Wurm", "Hill Giant")]
    [InlineData("Flametongue Kavu", 4, "Grizzly Bears", "Hill Giant")]
    [InlineData("Goblin Commando", 5, "Grizzly Bears", "Grizzly Bears")]
    public async Task ItCastsOneThatCanHitTheirCreature_WithItsOwnOnTheBattlefield(string name, int lands, string own, string their)
    {
        using var game = new TestGame(new(Deck: Library), new(Deck: Library));
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, "mcts"));
        for (var i = 0; i < lands; i++) game.Place(game.Alice, "Mountain");
        var mine = game.Place(game.Alice, own);
        var theirs = game.Place(game.Bob, their);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, "Hill Giant", ZoneType.Hand);

        await game.RunTurnAsync(game.Alice);

        card.Zone.Should().Be(ZoneType.Battlefield);
        theirs.Zone.Should().Be(ZoneType.Graveyard);
        mine.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ItHoldsKavu_WhenOnlyItsOwnCreaturesCouldBeHit()
    {
        using var game = new TestGame(new(Deck: Library), new(Deck: Library));
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, "mcts"));
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Grizzly Bears");
        var card = game.Place(game.Alice, "Flametongue Kavu", ZoneType.Hand);

        await game.RunTurnAsync(game.Alice);

        card.Zone.Should().Be(ZoneType.Hand);
    }

    // The same fault in the other answers of a cast: X was 0 in the search, and a
    // creature that returns "target creature" returned the first legal one.
    [Theory]
    [InlineData("Blaze", "Mountain", 5, "Hill Giant")]
    [InlineData("Walking Ballista", "Mountain", 4, "Grizzly Bears")]
    [InlineData("Man-o'-War", "Island", 3, "Craw Wurm")]
    public async Task ItCastsOneWhoseXOrTargetItChoosesAsItCasts(string name, string land, int lands, string their)
    {
        using var game = new TestGame(new(Deck: Library), new(Deck: Library));
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, "mcts"));
        for (var i = 0; i < lands; i++) game.Place(game.Alice, land);
        game.Place(game.Bob, their);
        var card = game.Place(game.Alice, name, ZoneType.Hand);

        await game.RunTurnAsync(game.Alice);

        card.Zone.Should().NotBe(ZoneType.Hand);
    }

    // CR 107.3a — one rule for X (XCastRule): what the search simulates is what will be cast.
    [Fact]
    public async Task InItsSearch_XIsTheRealSeatsX()
    {
        using var game = new TestGame(new(Deck: Library), new(Deck: Library));
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Mountain");
        var blaze = game.Place(game.Alice, "Blaze", ZoneType.Hand);
        var context = game.Context(game.Alice);

        var real = await BotSeat.Create(game.Alice, "Burn", 1).ChooseXAsync(context, blaze);
        var simulated = await new Majik.Bot.Search.SearchAgent(game.Alice).ChooseXAsync(context, blaze);

        real.Should().Be(4);
        simulated.Should().Be(real);
    }
}
