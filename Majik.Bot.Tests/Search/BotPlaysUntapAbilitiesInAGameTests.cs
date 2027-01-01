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
    // draw (CR 704.5b): the bot holds one while its own permanents, once for each Orb, are no fewer than its cards.
    [Theory]
    [InlineData("heuristic", 2, 3, 0, false)]
    [InlineData("mcts", 2, 3, 0, false)]
    [InlineData("heuristic", 2, 30, 0, true)]
    [InlineData("heuristic", 4, 3, 0, false)]
    [InlineData("heuristic", 4, 30, 0, true)]
    [InlineData("heuristic", 2, 8, 0, true)]
    [InlineData("heuristic", 2, 8, 1, false)]
    [InlineData("heuristic", 2, 30, 1, true)]
    public async Task TheBotCastsTheOrbOnlyWithCardsToSpare(string strategy, int seats, int library, int orbs, bool casts)
    {
        using var game = Seats(seats, library);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        for (var i = 0; i < orbs; i++) game.Place(game.Bob, "Mesmeric Orb");
        var bot = Bot(game, game.Alice, strategy);
        var orb = game.Place(game.Alice, "Mesmeric Orb", ZoneType.Hand);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        (action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, orb)).Should().Be(casts);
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
