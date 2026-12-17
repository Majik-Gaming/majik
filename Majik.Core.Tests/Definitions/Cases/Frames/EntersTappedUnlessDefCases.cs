using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EntersTappedUnlessDefCase : FrameCase<EntersTappedUnlessDef>
{
    protected override EntersTappedUnlessDef Make() => new(new APlayerHasLifeAtMost(13));

    protected override Shown<BuiltAbility> Built(EntersTappedUnlessDef frame) =>
        Shown<BuiltAbility>.Nothing("tapped entry is registered as a replacement");

    protected override Shown<CopySighting> OnACopy(EntersTappedUnlessDef frame) =>
        Shown<CopySighting>.Nothing("the copy's replacement is counted by Replacements");

    protected override int Replacements(EntersTappedUnlessDef frame) => 1;
}
