using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CountAsNamedCardDefCase : FrameCase<CountAsNamedCardDef>
{
    private static readonly CopyReading Contributes = new("contributes to a particular spell's named count",
        (copy, _) => copy.Abilities.OfType<CountAsNamedCardDef.Contribution>().Select(ability => (object?)ability.Definition));

    protected override CountAsNamedCardDef Make() => new("Fixture Counting Spell", "Fixture Counted Card");

    protected override Shown<BuiltAbility> Built(CountAsNamedCardDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<CountAsNamedCardDef.Contribution>(ability => ability.Definition, frame));

    protected override Shown<CopySighting> OnACopy(CountAsNamedCardDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Contributes, frame));
}
