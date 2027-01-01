using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>The bots with cards that act as a permanent becomes untapped (CR 701.26b), from public counts only.</summary>
[Trait("NotAGuard", "plays real games")]
public sealed class BotPlaysUntapAbilitiesInAGameTests
{
    private static TestGame Seats(int seats, int library)
    {
        var deck = Enumerable.Repeat("Island", library).ToArray();
        TestSeat Seat() => new(Deck: deck);
        return seats == 2 ? new TestGame(alice: Seat(), bob: Seat())
            : new TestGame(alice: Seat(), bob: Seat(), carol: Seat(), dave: Seat());
    }

    private static BotPlayerAgent Bot(TestGame game, Player player, string strategy)
    {
        var bot = new BotPlayerAgent(player, new BotConfig("Default", Strategy: strategy, RandomSeed: 1));
        game.SetAgent(player, bot);
        return bot;
    }

    // Mesmeric Orb mills a permanent's controller once for each untap (CR 701.17a) and an empty library loses at the next
    // draw (CR 704.5b): the bot holds one that could empty its library by then, and one that would empty its library before
    // anyone else's within a few turns. It counts every Orb and every permanent, whose untaps are public. The search bot
    // passes here with a full library too, so its rows only say that it never makes the bad play.
    [Theory]
    [InlineData("heuristic", 2, 3, 0, 8, false)]
    [InlineData("mcts", 2, 3, 0, 8, false)]
    [InlineData("heuristic", 4, 3, 0, 8, false)]
    [InlineData("heuristic", 2, 30, 0, 0, true)]
    [InlineData("heuristic", 4, 30, 0, 0, true)]
    [InlineData("heuristic", 2, 12, 0, 0, false)]
    [InlineData("heuristic", 2, 12, 0, 8, true)]
    [InlineData("heuristic", 4, 12, 0, 0, false)]
    [InlineData("heuristic", 2, 8, 1, 8, false)]
    [InlineData("heuristic", 2, 30, 1, 0, false)]
    [InlineData("heuristic", 2, 30, 1, 8, true)]
    public async Task TheBotCastsTheOrbOnlyWithCardsToSpare(string strategy, int seats, int library, int orbs, int theirs,
        bool casts)
    {
        using var game = Seats(seats, library);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        for (var i = 0; i < orbs; i++) game.Place(game.Bob, "Mesmeric Orb");
        for (var i = 0; i < theirs; i++) game.Place(game.Bob, "Island");
        var bot = Bot(game, game.Alice, strategy);
        var orb = game.Place(game.Alice, "Mesmeric Orb", ZoneType.Hand);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        (action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, orb)).Should().Be(casts);
    }

    // CR 118.12, 104.3c: one card for one is worth it when the hand has a card to spare, two for one always, and neither
    // when no card is left for the next draw.
    [Theory]
    [InlineData("heuristic", "Rescue Leopard", "Serra Angel", 10, true)]
    [InlineData("mcts", "Rescue Leopard", "Serra Angel", 10, true)]
    [InlineData("heuristic", "Rescue Leopard", "Grizzly Bears", 10, false)]
    [InlineData("heuristic", "Rescue Leopard", "Serra Angel", 1, false)]
    [InlineData("mcts", "Rescue Leopard", "Serra Angel", 0, false)]
    [InlineData("heuristic", "Kickoff Celebrations", "Grizzly Bears", 10, true)]
    [InlineData("heuristic", "Kickoff Celebrations", "Grizzly Bears", 2, false)]
    public async Task TheBotDiscardsToDrawOnlyWhenItGains(string strategy, string name, string inHand, int library, bool draws)
    {
        using var game = Seats(2, library);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Forest");
        game.SetTurn(game.Bob);
        game.Place(game.Alice, inHand, ZoneType.Hand);
        Bot(game, game.Alice, strategy);

        if (name == "Rescue Leopard") await TapThenUntap(game, (Permanent)game.Place(game.Alice, name));
        else
        {
            game.Enter(game.Alice, name);
            await game.ResolveAsync();
        }

        game.Alice.Zones.Graveyard.CardsView.Any(card => card.Name == inHand).Should().Be(draws);
        game.Alice.HasLost.Should().BeFalse();
    }

    private static async Task TapThenUntap(TestGame game, Permanent permanent)
    {
        using (game.Game.EnterScope())
        {
            Fx.Tap(permanent, permanent.Controller!).Should().BeTrue();
            Fx.Untap(permanent).Should().BeTrue();
        }

        await game.ResolveAsync();
    }

    private static int Named(Player player, string name) =>
        player.Zones.Battlefield.CardsView.Count(card => card.Name == name);

    // CR 603.5: the exile is offered on resolution. The bot takes it against an opponent's creature and refuses its own.
    [Theory]
    [InlineData("heuristic", true)]
    [InlineData("heuristic", false)]
    [InlineData("mcts", true)]
    [InlineData("mcts", false)]
    public async Task TheBotExilesOnlyAnOpponentsCreatureWithMacar(string strategy, bool theirs)
    {
        using var game = Seats(2, 10);
        var macar = (Permanent)game.Place(game.Alice, "King Macar, the Gold-Cursed");
        var own = game.Place(game.Alice, "Grizzly Bears");
        var other = theirs ? game.Place(game.Bob, "Grizzly Bears") : null;
        Bot(game, game.Alice, strategy);

        await TapThenUntap(game, macar);

        own.Zone.Should().Be(ZoneType.Battlefield);
        macar.Zone.Should().Be(ZoneType.Battlefield);
        if (other is not null) other.Zone.Should().Be(ZoneType.Exile);
        Named(game.Alice, "Gold Token").Should().Be(theirs ? 1 : 0);
    }

    // CR 118.12: the bot pays for the token when it has the mana.
    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task TheBotPaysForTheRaidersToken(string strategy)
    {
        using var game = Seats(2, 10);
        var raiders = (Permanent)game.Place(game.Alice, "Pheres-Band Raiders");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest");
        Bot(game, game.Alice, strategy);

        await TapThenUntap(game, raiders);

        Named(game.Alice, "Centaur Token").Should().Be(1);
    }
}
