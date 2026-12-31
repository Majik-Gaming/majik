using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 603.4, 608.2h, 701.60b. Read the designation on the source's own incarnation.</summary>
    internal sealed record SourceSuspected(Affected.ThisObject Source, bool Suspected) : ConditionDef
    {
        internal override bool AsksTheSource => true;
        internal override ObjectFilter AsFilter() => Suspected ? ObjectFilter.Suspected : !ObjectFilter.Suspected;
        internal override bool Holds(EffectContext context) => context.SourceView.Status is { } state && state.IsSuspected == Suspected;
        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            firing => firing.Source is Card source && firing.SourceView(source).Status is { } state && state.IsSuspected == Suspected;
    }
}
