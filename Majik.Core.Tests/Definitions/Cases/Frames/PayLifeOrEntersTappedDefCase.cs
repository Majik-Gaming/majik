using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PayLifeOrEntersTappedDefCase : FrameCase<PayLifeOrEntersTappedDef>
{
    protected override PayLifeOrEntersTappedDef Make() => new(2);

    protected override Shown<BuiltAbility> Built(PayLifeOrEntersTappedDef frame) =>
        Shown<BuiltAbility>.Nothing("paying as the land enters is a replacement");

    protected override Shown<CopySighting> OnACopy(PayLifeOrEntersTappedDef frame) =>
        Shown<CopySighting>.Nothing("the copy has its own replacement");

    protected override int Replacements(PayLifeOrEntersTappedDef frame) => 1;
}
