using Majik.Core.Cards.Types;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>"This permanent is an enchantment", "this permanent is a creature": the source has this card type now, as
    /// the layers have it (CR 205.2a, 603.4, 613.1d).</summary>
    public sealed record SourceCardType(Affected.ThisObject Source, CardType Type) : ConditionDef
    {
        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() => ObjectFilter.Is(Type);
    }
}
