using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class OwnEntryCountersDefCase : FrameCase<OwnEntryCountersDef>
{
    protected override OwnEntryCountersDef Make() => new(CounterType.MinusOneMinusOne, QuantityDef.Of(2));
    protected override Shown<BuiltAbility> Built(OwnEntryCountersDef frame) =>
        Shown<BuiltAbility>.Nothing("the permanent's entry effect is a replacement");
    protected override Shown<CopySighting> OnACopy(OwnEntryCountersDef frame) =>
        Shown<CopySighting>.Nothing("the entry effect is a replacement on the copy");
    protected override int Replacements(OwnEntryCountersDef frame) => 1;

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Kind = CounterType.PlusOnePlusOne },
        Make() with { Amount = QuantityDef.AnnouncedX },
        Make() with { Condition = new ConditionDef.YouAttackedWithAtLeast(1) },
        Make() with { Unless = true },
        Make() with { GrantedKeyword = "Trample" },
    ];
}
