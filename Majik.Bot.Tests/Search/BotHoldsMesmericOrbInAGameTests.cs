using FluentAssertions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>Mesmeric Orb mills a permanent's controller once for each untap (CR 701.17a), and an empty library loses at the
/// next draw (CR 704.5b): the bot holds it while its own permanents are no fewer than its cards. Public counts only.</summary>
[Trait("NotAGuard", "plays real games")]
public sealed class BotHoldsMesmericOrbInAGameTests
{
    [Theory]
    [InlineData("heuristic", 2, 3, false)]
    [InlineData("mcts", 2, 3, false)]
    [InlineData("heuristic", 2, 30, true)]
    [InlineData("heuristic", 4, 3, false)]
    [InlineData("heuristic", 4, 30, true)]
    public async Task TheBotCastsTheOrbOnlyWithCardsToSpare(string strategy, int seats, int library, bool casts)
    {
        var deck = Enumerable.Repeat("Island", library).ToArray();
        TestSeat Seat() => new(Deck: deck);
        using var game = seats == 2 ? new TestGame(alice: Seat(), bob: Seat())
            : new TestGame(alice: Seat(), bob: Seat(), carol: Seat(), dave: Seat());
        game.SetTurn(game.Alice);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: strategy, RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        var orb = game.Place(game.Alice, "Mesmeric Orb", ZoneType.Hand);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        (action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, orb)).Should().Be(casts);
    }
}
