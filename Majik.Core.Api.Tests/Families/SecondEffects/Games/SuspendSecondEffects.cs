using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class SuspendSecondEffects : ISecondEffectGames
{
    private static readonly string[] Helpers =
        ["Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes", "Grizzly Bears",
            SuspendDefinitionsInAGameTests.Tax, "Hill Giant", "Sol Ring"];

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("cost increase", ReadTime.Pay,
            nameof(SuspendDefinitionsInAGameTests.ThePrintedCardSuspendsAndCastsBesideATaxAtTwoAndFourSeats), Helpers),
        Game("stack interaction", ReadTime.Resolve,
            nameof(SuspendDefinitionsInAGameTests.ThePrintedCardHandlesResponsesAndDepartureAtTwoAndFourSeats),
            [.. Helpers, "Counterspell"]),
    ];

    private static SecondEffectGame Game(string property, ReadTime time, string method, string[] helpers) =>
        new(new(SuspendKeywordFamily.FamilyName, "source/suspend cast", property, time), "Rift Bolt",
            "family:suspend-keyword(1—{R})", "ability[0]", new SuspendDef(1, "{R}"),
            typeof(SuspendDefinitionsInAGameTests), method, ["Rift Bolt"], helpers);
}
