using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EscapedEntryCountersDefCase : FrameCase<EscapedEntryCountersDef>
{
    protected override EscapedEntryCountersDef Make() => new(CounterType.PlusOnePlusOne, 1, CounterType.Flying);
    protected override Shown<BuiltAbility> Built(EscapedEntryCountersDef frame) =>
        Shown<BuiltAbility>.Nothing("the entry effect is a replacement");
    protected override Shown<CopySighting> OnACopy(EscapedEntryCountersDef frame) =>
        Shown<CopySighting>.Nothing("the copy retains the entry replacement");
    internal override IEnumerable<object> Different() =>
        [Make() with { Kind = CounterType.Menace }, Make() with { Count = 2, OrKind = null }, Make() with { OrKind = null }];
    protected override int Replacements(EscapedEntryCountersDef frame) => 1;
}
