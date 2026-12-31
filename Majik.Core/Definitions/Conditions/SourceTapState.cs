using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>The source is tapped or untapped as the ability triggers and resolves (CR 603.4).
    /// Reads the source's own incarnation, with its last known status if it left or phased out (CR 400.7, 608.2h, 702.26b).</summary>
    public sealed record SourceTapState(Affected.ThisObject Source, bool Tapped) : ConditionDef
    {
        public bool ChecksEnchantedCreature { get; init; }

        internal override bool AsksTheSource => true;
        internal override ObjectFilter AsFilter() => Tapped ? ObjectFilter.Tapped : !ObjectFilter.Tapped;

        internal override bool Holds(EffectContext context) =>
            context.Source is not null && Matches(context.SourceView.Status);

        private bool Matches(PermanentState? status) =>
            (ChecksEnchantedCreature ? status?.CurrentHost?.IsTapped ?? status?.DepartedHost?.Status.IsTapped : status?.IsTapped) == Tapped;

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            ChecksEnchantedCreature ? firing => firing.Source is Card source && Matches(firing.SourceView(source).Status)
            : Tapped ? SourceStatusIf.Tapped : SourceStatusIf.Untapped;
    }
}
