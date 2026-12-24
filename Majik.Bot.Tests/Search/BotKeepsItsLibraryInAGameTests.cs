using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// The bot and a short library, in real games (CR 121.4, 704.5b): it keeps one card for its next draw step, draws as
/// ever from a healthy one, finishes an opponent who holds less than a draw gives, and casts no draw of nothing. The
/// search strategy is offered to two seats only; at four the same setting seats the heuristic bot.
/// </summary>
[Trait("NotAGuard", "plays real games")]
public sealed class BotKeepsItsLibraryInAGameTests
{
    private static string[] Cards(int count) => [.. Enumerable.Repeat("Island", count)];

    private static (TestGame Game, BotPlayerAgent Bot) NewGame(int library, int opponents = 1, int bobLibrary = 20,
        string strategy = "heuristic", int carolLibrary = 20)
    {
        var game = new TestGame(alice: new(Deck: Cards(library)), bob: new(Deck: Cards(bobLibrary)),
            carol: opponents > 1 ? new(Deck: Cards(carolLibrary)) : null,
            dave: opponents > 2 ? new(Deck: Cards(20)) : null);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: strategy, RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        for (var i = 0; i < 10; i++) game.Place(game.Alice, "Island");
        return (game, bot);
    }

    private static async Task<bool> BotCasts(TestGame game, BotPlayerAgent bot, ICard card)
    {
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (action is not PriorityAction.CastSpell cast || !ReferenceEquals(cast.Card, card)) return false;
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();
        await game.ResolveAsync();
        return true;
    }

    private static int Library(Player player) => player.Zones.Library.CardsView.Count;

    [Theory]
    [InlineData("heuristic", 1, 1)]
    [InlineData("heuristic", 1, 2)]
    [InlineData("heuristic", 3, 2)]
    [InlineData("mcts", 1, 2)]
    [InlineData("mcts", 3, 2)]
    public async Task Divination_IsHeld_WhenItWouldLeaveNothingToDrawNextTurn(string strategy, int opponents, int library)
    {
        var (game, bot) = NewGame(library, opponents, strategy: strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();

        Library(game.Alice).Should().Be(library);
        game.Alice.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 3)]
    public async Task Divination_IsCast_FromALibraryThatCanSpareIt(string strategy, int opponents)
    {
        var (game, bot) = NewGame(3, opponents, strategy: strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        Library(game.Alice).Should().Be(1);
    }

    [Fact]
    public async Task TheSearchBot_CastsDivination_FromAFullLibrary()
    {
        var (game, bot) = NewGame(20, strategy: "mcts");
        using var open = game;
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();
    }

    [Theory]
    [InlineData("Sift", 3)]
    [InlineData("Careful Study", 2)]
    [InlineData("Harmonize", 3)]
    [InlineData("Vision Skeins", 2)]
    [InlineData("Prosperity", 1)]
    public async Task ADrawTheLibraryCanNotSpare_IsHeld(string name, int library)
    {
        var (game, bot) = NewGame(library);
        using var open = game;
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();

        game.Alice.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 3)]
    public async Task Braingeyser_DrawsNoMoreThanTheLibraryCanSpare(string strategy, int opponents)
    {
        var (game, bot) = NewGame(4, opponents, strategy: strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Braingeyser", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        Library(game.Alice).Should().Be(1);
        game.Alice.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 3)]
    [InlineData("mcts", 1)]
    public async Task Braingeyser_FinishesAnOpponentWithAShortLibrary(string strategy, int opponents)
    {
        var (game, bot) = NewGame(20, opponents, bobLibrary: 3, strategy: strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Braingeyser", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        game.Bob.HasLost.Should().BeTrue();
        Library(game.Alice).Should().Be(20);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task AncestralRecall_GoesToTheOpponentItFinishes(int opponents)
    {
        var (game, bot) = NewGame(20, opponents, bobLibrary: 2);
        using var open = game;
        var spell = game.Place(game.Alice, "Ancestral Recall", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        game.Bob.HasLost.Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task AncestralRecall_IsTheBotsOwnFromAHealthyLibrary(int opponents)
    {
        var (game, bot) = NewGame(20, opponents);
        using var open = game;
        var spell = game.Place(game.Alice, "Ancestral Recall", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        Library(game.Alice).Should().Be(17);
    }

    [Theory]
    [InlineData("Braingeyser", 2)]
    [InlineData("Prosperity", 1)]
    public async Task ADrawForXZero_IsNeverCast(string name, int lands)
    {
        using var game = new TestGame(alice: new(Deck: Cards(20)));
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        for (var i = 0; i < lands; i++) game.Place(game.Alice, "Island");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();
    }

    [Fact]
    public async Task NaturesResurgence_WithOnlyTheOpponentsCreaturesToCount_IsNotCast()
    {
        var (game, bot) = NewGame(20);
        using var open = game;
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, "Nature's Resurgence", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();
    }

    [Theory]
    [InlineData("Secret Rendezvous", 3)]
    [InlineData("Bargain", 1)]
    public async Task ADrawThatIsSharedOrGiven_IsHeld_WhenTheBotCanNotSpareIt(string name, int library)
    {
        // Bargain's card goes to the opponent: only the shared one is the bot's own.
        var (game, bot) = NewGame(library);
        using var open = game;
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Plains");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().Be(name == "Bargain");

        game.Alice.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task ASharedDraw_GoesToTheLeastThreateningOpponent()
    {
        var (game, bot) = NewGame(20, opponents: 3);
        using var open = game;
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Plains");
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Carol, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Secret Rendezvous", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        Library(game.Bob).Should().Be(20);
        Library(game.Carol).Should().Be(20);
        Library(game.Game.Players[3]).Should().Be(17);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)]
    public async Task AnEntersDraw_IsNotCommittedToFromAShortLibrary(int library, bool casts)
    {
        var (game, bot) = NewGame(library);
        using var open = game;
        var creature = game.Place(game.Alice, "Cloudkin Seer", ZoneType.Hand);

        (await BotCasts(game, bot, creature)).Should().Be(casts);
    }

    [Fact]
    public async Task AHandWrittenDrawSpell_IsHeldByItsText()
    {
        var (game, bot) = NewGame(2);
        using var open = game;
        var spell = game.Place(game.Alice, "Brainstorm", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();
    }

    [Fact]
    public async Task WithLaboratoryManiac_TheLibraryIsNoBound()
    {
        var (game, bot) = NewGame(1);
        using var open = game;
        game.Place(game.Alice, "Laboratory Maniac");
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task AnOfferToDraw_IsDeclinedOnTheLastCard(int library, bool accepts)
    {
        var (game, bot) = NewGame(library);
        using var open = game;

        (await bot.ChooseYesNoAsync("Draw a card?", Majik.Core.Cards.BotIntent.Draw)).Should().Be(accepts);
    }
}
