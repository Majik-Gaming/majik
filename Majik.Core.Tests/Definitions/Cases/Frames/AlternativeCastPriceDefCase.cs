using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AlternativeCastPriceDefCase : FrameCase<AlternativeCastPriceDef>
{
    protected override AlternativeCastPriceDef Make() => new(PrintedAlternativeCostParser.TryParse(
        "You may pay 1 life and exile a blue card from your hand rather than pay this spell's mana cost.")!);

    protected override Shown<BuiltAbility> Built(AlternativeCastPriceDef frame) =>
        Shown<BuiltAbility>.Nothing("CR 118.9: another way to cast the card, no ability of the built card.");

    protected override Shown<CopySighting> OnACopy(AlternativeCastPriceDef frame) =>
        Shown<CopySighting>.Nothing("CR 707.10: a copy of a spell is not cast, so no cost of its is chosen.");
}
