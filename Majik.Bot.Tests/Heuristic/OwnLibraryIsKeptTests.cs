using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>The bots' judges hold back what would mill the last of their own library: a mill takes at most what is there
/// (CR 701.17b), and the next draw then loses the game (CR 704.5b).</summary>
public sealed class OwnLibraryIsKeptTests
{
    [Theory]
    [InlineData(10, 0, 5, true)]
    [InlineData(5, 0, 5, true)]
    [InlineData(4, 0, 5, false)]
    [InlineData(3, 0, 0, false)] // nothing is left to lose
    [InlineData(0, 5, 5, false)] // drawing the last card is no loss yet
    [InlineData(0, 6, 5, true)]
    [InlineData(3, 2, 5, true)]
    [InlineData(3, 1, 0, true)]
    public void AMillOrADrawThatLeavesNothingToDraw_IsSeen(int mill, int draw, int library, bool empties)
    {
        using var game = new TestGame();
        var bot = game.Alice;
        SetLibrary(game, library);
        var source = game.Place(bot, "Memnite");
        EffectDef effect = new EffectDef.Sequence(Seq.Of<EffectDef>(
            Milling(mill),
            new EffectDef.Draw(new QuantityDef.Fixed(draw))));

        Assert.Equal(empties, effect.EmptiesLibrary(new LibraryTakeProbe(bot, source, 0, game.Context(bot), [bot]), bot));
    }

    // The bots' judge of a mode, asked about "Mill ten cards" beside a mode that loses 1 life.
    [Theory]
    [InlineData(5, 1)]
    [InlineData(40, 0)]
    public void AModeThatMillsTheWholeLibrary_IsNotChosen(int library, int expected)
    {
        var definition = CardDefinition.Sorcery("Divination", "{2}{U}").WithSpell(new SpellDef(default,
            new EffectDef.Modal(1, 1, Seq.Of(
                new ModeDef("Mill ten cards.", default, Milling(10)),
                new ModeDef("You lose 1 life.", default, new EffectDef.LoseLife(LifeLosers.You, new QuantityDef.Fixed(1))))))).Build();
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [definition.Name] = definition });
        SetLibrary(game, library);
        var spell = game.Place(game.Alice, definition.Name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        var context = game.Context(game.Alice);
        var modes = context.SpellDefinitions!.Invoke(spell, game.Alice)!;

        Assert.Equal([expected], ModeJudge.Choose(context, game.Alice, spell, modes, [0, 1], 1, holds: null)!);
    }

    private static EffectDef Milling(int count) => new EffectDef.Mill(new Drawers.You(), new QuantityDef.Fixed(count));

    private static void SetLibrary(TestGame game, int count)
    {
        foreach (var card in game.Alice.Zones.Library.CardsView.ToList()) game.Alice.Zones.Library.RemoveCard(card);
        for (var i = 0; i < count; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
    }
}
