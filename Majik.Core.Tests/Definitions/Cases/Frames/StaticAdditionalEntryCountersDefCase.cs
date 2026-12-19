using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticAdditionalEntryCountersDefCase : FrameCase<StaticAdditionalEntryCountersDef>
{
    protected override StaticAdditionalEntryCountersDef Make() =>
        new(ObjectFilter.Is(CardSubtype.Dragon) & ObjectFilter.YouControl, 1);

    protected override Shown<BuiltAbility> Built(StaticAdditionalEntryCountersDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(StaticAdditionalEntryCountersDef frame) =>
        Shown<CopySighting>.Nothing("the copy gets the entry effect through Replacements");

    protected override int Replacements(StaticAdditionalEntryCountersDef frame) => 1;
}
