using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EntersTappedUnlessPlayerLifeDefCase : FrameCase<EntersTappedUnlessPlayerLifeDef>
{
    protected override EntersTappedUnlessPlayerLifeDef Make() => new(13);

    protected override Shown<BuiltAbility> Built(EntersTappedUnlessPlayerLifeDef frame) =>
        Shown<BuiltAbility>.Nothing("tapped entry is registered as a replacement");

    protected override Shown<CopySighting> OnACopy(EntersTappedUnlessPlayerLifeDef frame) =>
        Shown<CopySighting>.Nothing("the copy's replacement is counted by Replacements");

    protected override int Replacements(EntersTappedUnlessPlayerLifeDef frame) => 1;
}
