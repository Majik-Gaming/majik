using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 603.4, 603.10a, 608.2h. A past-tense predicate on the permanent named by a singular
    /// departure. Its old incarnation supplies the same characteristics after the move and after a return.</summary>
    public sealed record DepartingPermanent(ObjectFilter Test, string Pronoun = "It") : ConditionDef
    {
        internal override bool AsksTheEventObject => true;
        internal override ObjectFilter AsFilter() => Test;

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
            firing.Definition?.When switch
            {
                TriggerDef.ObjectLeaves when firing.TriggeringObject is TriggeringObject.Departure departed =>
                    Matches(departed.Card, departed.Object),
                TriggerDef.DiesSelf or TriggerDef.LeavesSelf or TriggerDef.EntersOrDiesSelf
                    when firing.Source is Permanent source && firing.SourceObject is { } original => Matches(source, original),
                _ => false,
            };

        internal bool Matches(Card card, ObjectRef original)
        {
            if (Test is ObjectFilter.PowerCompared power)
                return ObjectViews.EntrantBodyOf(card, original).Power is { } value && power.Includes(value);

            var counters = TrackedObject.OnBattlefield(card, original)?.Counters;
            counters ??= ObjectViews.LastSeen(card, original) is { Zone: ZoneType.Battlefield } last
                ? last.Status.Counters : null;
            return counters is not null && Test switch
            {
                ObjectFilter.WithCounters minimum => minimum.Includes(counters),
                ObjectFilter.Not { A: ObjectFilter.WithCounters minimum } => !minimum.Includes(counters),
                _ => false,
            };
        }
    }
}
