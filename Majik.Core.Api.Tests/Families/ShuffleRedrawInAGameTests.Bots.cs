using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ShuffleRedrawInAGameTests
{
    // CR 608.2c: the redraw is made from the library the shuffle has filled.
    [Theory]
    [InlineData(5, 30, 0)]
    [InlineData(5, 0, 7)]
    [InlineData(5, 3, 4)]
    public void TheForecastCountsTheCardsShuffledIn(int library, int graveyard, int taken)
    {
        using var game = NewTable(2);
        Fill(game, game.Bob, library, graveyard);
        var wheel = game.Place(game.Alice, Echo, ZoneType.Hand);
        var context = game.Context(game.Alice);
        var effect = context.SpellDefinitions!(wheel, game.Alice)!.Effect!;

        Assert.Equal(taken, effect.CardsTakenFromLibrary(new LibraryTakeProbe(game.Alice, wheel, 0, context, []), game.Bob));
    }

    [Theory]
    [InlineData(false, 30, true)]
    [InlineData(true, 30, true)]
    [InlineData(false, 0, false)]
    [InlineData(true, 0, false)]
    public async Task ABotWithAShortLibraryWheelsOnlyWithCardsToShuffleIn(bool heuristic, int graveyard, bool casts)
    {
        using var game = NewTable(2);
        Fill(game, game.Alice, library: 5, graveyard);
        Fill(game, game.Bob, library: 30, graveyard: 0);
        for (var i = 0; i < 6; i++) game.Place(game.Bob, "Island", ZoneType.Hand);
        var wheel = game.Place(game.Alice, Echo, ZoneType.Hand);

        Assert.Equal(casts, await Casts(game, SeatBot(game, heuristic, lands: 6), wheel));
    }

    // Nothing to deny and nothing to refill: the card stays in hand. The last column is who shuffles.
    [Theory]
    [InlineData("Reminisce", 0, 0, false, 30, "")]
    [InlineData("Reminisce", 20, 20, false, 30, "")]
    [InlineData("Reminisce", 0, 0, true, 30, "Bob")]
    [InlineData("Reminisce", 20, 0, false, 2, "Alice")]
    [InlineData("Reminisce", 0, 20, false, 2, "")]
    [InlineData("Mnemonic Nexus", 0, 20, false, 30, "")]
    [InlineData("Mnemonic Nexus", 0, 0, true, 30, "Alice,Bob")]
    [InlineData("Mnemonic Nexus", 20, 0, false, 2, "Alice,Bob")]
    [InlineData("Learn from the Past", 0, 0, false, 30, "Alice")]
    [InlineData("Learn from the Past", 0, 0, true, 30, "Bob")]
    [InlineData("Clear the Mind", 20, 0, false, 5, "Alice")]
    public async Task BothBotsShuffleAGraveyardForAReason(string name, int own, int other, bool flashback, int library, string shuffled)
    {
        foreach (var heuristic in new[] { false, true })
        {
            using var game = NewTable(2);
            Fill(game, game.Alice, library, own);
            Fill(game, game.Bob, library: 30, other);
            if (flashback) game.Place(game.Bob, "Deep Analysis", ZoneType.Graveyard);
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            var shuffles = game.Record<LibraryShuffledEvent>();
            var bot = SeatBot(game, heuristic, lands: 5);

            Assert.Equal(shuffled.Length > 0, await Casts(game, bot, spell));
            await game.ResolveAsync();

            Assert.Equal(shuffled, string.Join(",", shuffles.Select(e => e.Player.Name)));
        }
    }

    // CR 601.2h, 702.34a: a flashback cost beside mana must be payable, or the engine refuses the cast.
    [Theory]
    [InlineData("Dread Return")]
    [InlineData("Lava Dart")]
    [InlineData("Battle Screech")]
    public async Task TheHeuristicBotProposesNoFlashbackItCannotPay(string name)
    {
        using var game = NewTable(2);
        Stock(game);
        game.Place(game.Alice, "Serra Angel", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, name, ZoneType.Graveyard);

        Assert.False(await Casts(game, SeatBot(game, heuristic: true, lands: 0), spell));
    }

    private static void Fill(TestGame game, Player player, int library, int graveyard)
    {
        for (var i = 0; i < library; i++) game.Place(player, "Plains", ZoneType.Library);
        for (var i = 0; i < graveyard; i++) game.Place(player, "Plains", ZoneType.Graveyard);
    }

    private static IPlayerAgent SeatBot(TestGame game, bool heuristic, int lands)
    {
        for (var i = 0; i < lands; i++) game.Place(game.Alice, "Island");
        IPlayerAgent bot = heuristic ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false));
        game.SetAgent(game.Alice, bot);
        return bot;
    }

    private static async Task<bool> Casts(TestGame game, IPlayerAgent bot, ICard card)
    {
        if (await bot.ChoosePriorityActionAsync(game.Context(game.Alice)) is not PriorityAction.CastSpell cast
            || !ReferenceEquals(cast.Card, card)) return false;
        Assert.True(await game.ActAsync(game.Alice, cast));
        return true;
    }
}
