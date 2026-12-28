using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public enum EntrantMeasure { Power, Toughness, PowerOrToughness }

public enum EntrantComparisonWords { ItHas, ThatCreatureHas, ThatCreatures, Its, EachCharacteristic }

public abstract partial record ConditionDef
{
    /// <summary>Compares the event's creature with the source at each check (CR 603.4, 613).
    /// Both reads use the original battlefield objects, even after either leaves or phases out (CR 400.7, 608.2h, 702.26b).
    /// Power and toughness compare independently, and a noncreature has neither (CR 208.3, 702.100c).</summary>
    public sealed record EntrantComparedWithSource(EntrantMeasure Measure, bool Greater, string SourceReference,
        EntrantComparisonWords Words) : ConditionDef
    {
        internal override bool AsksTheEventObject => true;
        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("A relative comparison needs both named battlefield objects.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
            firing.Source is Permanent source && firing.SourceObject is { } original
            && firing.TriggeringObject is { } entrant && Compare(entrant, source, original);

        internal override bool Holds(EffectContext context) =>
            context.Source is { } source && context.Resolution.SourceObject is { } original
            && context.Resolution.TriggeringObject is { } entrant && Compare(entrant, source, original);

        private bool Compare(TriggeringObject entrant, Permanent source, ObjectRef original) =>
            Matches(entrant.BattlefieldBody, ObjectViews.EntrantBodyOf(source, original));

        internal bool Matches((int? Power, int? Toughness) entrant, (int? Power, int? Toughness) source)
        {
            return (Measure is EntrantMeasure.Power or EntrantMeasure.PowerOrToughness && Compare(entrant.Power, source.Power))
                || (Measure is EntrantMeasure.Toughness or EntrantMeasure.PowerOrToughness && Compare(entrant.Toughness, source.Toughness));

            bool Compare(int? entered, int? own) => Greater ? entered > own : entered < own;
        }
    }
}
