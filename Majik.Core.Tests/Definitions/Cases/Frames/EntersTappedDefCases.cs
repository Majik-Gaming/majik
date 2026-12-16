using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EntersTappedDefCase : FrameCase<EntersTappedDef>
{
    protected override EntersTappedDef Make() => new();

    protected override Shown<BuiltAbility> Built(EntersTappedDef frame) =>
        Shown<BuiltAbility>.Nothing("tapped entry is registered as a replacement");

    protected override Shown<CopySighting> OnACopy(EntersTappedDef frame) =>
        Shown<CopySighting>.Nothing("the copy's replacement is counted by Replacements");

    protected override int Replacements(EntersTappedDef frame) => 1;
}
