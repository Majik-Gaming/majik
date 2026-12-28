using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefExileThenReturnCase : RecordCase<EffectDef.ExileThenReturn>
{
    protected override EffectDef.ExileThenReturn Make() =>
        new(new Affected.Target(0), ReturnTime.Now, ReturnedUnder.Owner);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.ExileThenReturn(new Affected.Target(1), ReturnTime.Now, ReturnedUnder.Owner),
        new EffectDef.ExileThenReturn(new Affected.Target(0), ReturnTime.NextEndStep, ReturnedUnder.Owner),
        new EffectDef.ExileThenReturn(new Affected.Target(0), ReturnTime.Now, ReturnedUnder.You),
        new EffectDef.ExileThenReturn(new Affected.Target(0), ReturnTime.Now, ReturnedUnder.Owner) { Tapped = true },
        new EffectDef.ExileThenReturn(new Affected.Target(0), ReturnTime.Now, ReturnedUnder.Owner)
            { With = (CounterType.PlusOnePlusOne, 1) },
        new EffectDef.ExileThenReturn(new Affected.Target(0), ReturnTime.Now, ReturnedUnder.Owner) { Noun = ReturnNoun.ThatCard },
        new EffectDef.ExileThenReturn(new Affected.Target(0), ReturnTime.Now, ReturnedUnder.Owner) { TimeFirst = true },
        new EffectDef.ExileThenReturn(new Affected.Target(0), ReturnTime.Now, ReturnedUnder.Owner) { OwnersPlural = true },
    ];

    internal override IEnumerable<RefusedDefinition> Refused() => [];
}
