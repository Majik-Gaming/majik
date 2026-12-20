using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DestroyAndPutCountersOnSelfCase : RecordCase<EffectDef.DestroyAndPutCountersOnSelf>
{
    protected override EffectDef.DestroyAndPutCountersOnSelf Make() =>
        new(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature))), CounterType.PlusOnePlusOne);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.DestroyAndPutCountersOnSelf(new Affected.Each(Selector.Permanents(
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.HasKeyword("Flying"))), CounterType.PlusOnePlusOne),
        new EffectDef.DestroyAndPutCountersOnSelf(new Affected.Each(Selector.Permanents(
            ObjectFilter.Is(CardType.Creature))), CounterType.Charge),
    ];
}
