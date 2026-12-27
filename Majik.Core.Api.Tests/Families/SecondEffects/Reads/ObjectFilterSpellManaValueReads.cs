using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ObjectFilterSpellManaValueReads : SecondEffectRead<ObjectFilter.SpellManaValue>
{
    internal override ReadFlow Read(ObjectFilter.SpellManaValue node, ref ReadContext read)
    {
        // CR 202.3, 709.3: the stack spell has the chosen half's mana value with its announced X.
        read.Add("target/stack spell", "ManaValue", read.Time);
        return ReadFlow.Stop;
    }
}
