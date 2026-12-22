using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class HarmonizeDefCase : FrameCase<HarmonizeDef>
{
    protected override HarmonizeDef Make() => new("{5}{U}");

    protected override Shown<BuiltAbility> Built(HarmonizeDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter), ("Harmonize", frame.Cost)));

    protected override Shown<CopySighting> OnACopy(HarmonizeDef frame) =>
        Shown<CopySighting>.NoGeneratedCardYet("only instants and sorceries have harmonize, and no card of them is copied as an object");
}
