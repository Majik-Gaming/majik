using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The case of the mana ability that triggers on mana of the chosen color being added (CR 605.1b).</summary>
internal sealed class ManaAddedDefCase : FrameCase<ManaAddedDef>
{
    // The record has no values of its own, so there is none it must differ from.
    protected override ManaAddedDef Make() => new();

    private static readonly CopyReading Watchers = new("its mana-added abilities",
        (copy, _) => copy.Abilities.OfType<ManaAddedAbility>().Select(_ => (object?)nameof(ManaAddedAbility)));

    protected override Shown<BuiltAbility> Built(ManaAddedDef frame) => Shown<BuiltAbility>.Of(BuiltAbility.Of<ManaAddedAbility>());

    protected override Shown<CopySighting> OnACopy(ManaAddedDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Watchers, nameof(ManaAddedAbility)));
}
