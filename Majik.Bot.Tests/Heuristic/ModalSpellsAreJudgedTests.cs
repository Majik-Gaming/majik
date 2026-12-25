using Majik.Bot.Search;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>A modal spell passes its effect to the bots' rules, and a mode is chosen by what it does on the board, not in
/// printed order (CR 601.2b, 700.2).</summary>
[Trait("Category", "Guard")]
public sealed class ModalSpellsAreJudgedTests
{
    private static TestGame Game(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        return new(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
    }

    private static (bool Held, int? Mode) Judge(TestGame game, string name, string mana)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.SetTurn(game.Alice);
        var context = game.Context(game.Alice);
        var held = EmptySpellRule.DoesNothing(context, game.Alice, spell, free: false);
        var definition = context.SpellDefinitions!.Invoke(spell, game.Alice)!;
        var best = ModeJudge.Choose(context, game.Alice, spell, definition, [.. Enumerable.Range(0, definition.Modes.Count)], 1);
        return (held, best is [var mode] ? mode : null);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void WhenEveryModeDoesNothing_TheSpellIsHeld(int seats)
    {
        using var game = Game(seats);

        Assert.True(Judge(game, "Cleansing Nova", "{3}{W}{W}").Held);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void WhenEveryModeOnlyHurtsItsCaster_TheSpellIsHeld(int seats)
    {
        using var game = Game(seats);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Loxodon Warhammer");

        Assert.True(Judge(game, "Cleansing Nova", "{3}{W}{W}").Held);
    }

    [Theory]
    [InlineData(2, "Grizzly Bears", 0)]
    [InlineData(4, "Grizzly Bears", 0)]
    [InlineData(2, "Loxodon Warhammer", 1)]
    [InlineData(4, "Loxodon Warhammer", 1)]
    public void TheModeIsChosenByWhatItDoesOnTheBoard(int seats, string opposing, int mode)
    {
        using var game = Game(seats);
        game.Place(seats > 2 ? game.Carol! : game.Bob, opposing);

        var judged = Judge(game, "Cleansing Nova", "{3}{W}{W}");

        Assert.False(judged.Held);
        Assert.Equal(mode, judged.Mode);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheBotCastsItForTheModeItJudged(int seats)
    {
        using var game = Game(seats);
        var relic = game.Place(seats > 2 ? game.Carol! : game.Bob, "Loxodon Warhammer");
        var spell = game.Place(game.Alice, "Cleansing Nova", ZoneType.Hand);
        game.AddMana(game.Alice, "{3}{W}{W}");
        game.SetTurn(game.Alice);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.True(action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, spell));
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, relic.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ADrawModeThatWouldLoseTheGameIsNotChosen(int seats)
    {
        var empty = new TestSeat();
        using var game = new TestGame(empty, new TestSeat(), seats > 2 ? new TestSeat() : null,
            dave: seats > 3 ? new TestSeat() : null);

        var judged = Judge(game, "Sultai Charm", "{B}{G}{U}");

        Assert.True(judged.Held);
        Assert.Null(judged.Mode);
    }
}
