using Majik.Core.Definitions;
using Majik.Core.Rules;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame case of <see cref="NoMaximumHandSizeDef"/> (#6521): "You have no maximum hand size."</summary>
internal sealed class NoMaximumHandSizeDefCase : FrameCase<NoMaximumHandSizeDef>
{
    // CR 707.2: a copy has the copiable ability, whose controller is then the copy's.
    private const string Ability = "no maximum hand size";

    private static readonly CopyReading OwnNoMaximums = new("its own no-maximum-hand-size abilities",
        (copy, _) => copy.Abilities.OfType<NoMaximumHandSizeAbility>().Select(_ => (object?)Ability));

    protected override NoMaximumHandSizeDef Make() => new();

    // CR 402.2, 604.1: one static ability of the permanent, no replacement effect.
    protected override Shown<BuiltAbility> Built(NoMaximumHandSizeDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<NoMaximumHandSizeAbility>());

    protected override Shown<CopySighting> OnACopy(NoMaximumHandSizeDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(OwnNoMaximums, Ability));
}
