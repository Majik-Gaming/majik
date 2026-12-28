using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class OptionalTopRevealLifeLossSecondEffects : ISecondEffectGames
{
    private static readonly string Citation = "family:triggered(watched-event;At the beginning of your end step^ "
        + OptionalTopRevealLifeLossRow.Words.Replace(",", "^", StringComparison.Ordinal) + ".)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(TriggeredLineFamily.FamilyName, "operand/revealed top maximum", "other faces", ReadTime.Resolve),
            OptionalTopRevealInAGameTests.Omen, Citation, "ability[0].Effect.Then.Amount", new QuantityDef.RevealedTopMaxManaValue(),
            typeof(OptionalTopRevealInAGameTests), nameof(OptionalTopRevealInAGameTests.TheRevealedSplitCardSuppliesItsCombinedManaValue),
            [4, true], ["Wear // Tear"]),
    ];
}
