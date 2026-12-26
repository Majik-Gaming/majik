using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class StaticFlashbackGrantSecondEffects : ISecondEffectGames
{
    private const string Reader = StaticFlashbackGrantFamily.FamilyName;
    public IEnumerable<SecondEffectGame> Games =>
    [
        Tax(StaticFlashbackGrantInAGameTests.Lier, "always", false),
        Tax(StaticFlashbackGrantInAGameTests.Return, "your-turn", true),
        Control(StaticFlashbackGrantInAGameTests.Lier, "always", false),
        Control(StaticFlashbackGrantInAGameTests.Return, "your-turn", true),
    ];

    private static SecondEffectGame Tax(string card, string wording, bool duringYourTurn) =>
        Game(card, wording, duringYourTurn, "cost increase",
            nameof(StaticFlashbackGrantInAGameTests.WholeCardWithAnotherEffectInPlay), [card, 2],
            [StaticFlashbackGrantInAGameTests.Instant, StaticFlashbackGrantInAGameTests.Tax]);

    private static SecondEffectGame Control(string card, string wording, bool duringYourTurn) =>
        Game(card, wording, duringYourTurn, "Controller",
            nameof(StaticFlashbackGrantInAGameTests.TheNewControllerGetsTheGrantAtThePrintedTime), [card, duringYourTurn],
            [StaticFlashbackGrantInAGameTests.Instant]);

    private static SecondEffectGame Game(string card, string wording, bool duringYourTurn,
        string property, string method, object[] row, string[] helpers) =>
        new(new(Reader, duringYourTurn ? "source/own-turn graveyard grant" : "source/graveyard grant", property, ReadTime.Offer), card,
            $"family:{Reader}({wording})", "ability[0]", new StaticFlashbackGrantDef(duringYourTurn),
            typeof(StaticFlashbackGrantInAGameTests), method, row, helpers);
}
