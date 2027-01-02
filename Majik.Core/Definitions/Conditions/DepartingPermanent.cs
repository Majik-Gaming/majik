using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 603.4, 603.10a, 608.2h. A predicate on the permanent named by a singular
    /// departure. Its old incarnation supplies the same characteristics after the move and after a return.</summary>
    public sealed record DepartingPermanent(ObjectFilter Test, string Pronoun = "It", bool ContractedSubject = false) : ConditionDef
    {
        internal override bool AsksTheEventObject => true;
        internal override ObjectFilter AsFilter() => Test;

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
            SubjectOf(firing) is { } departed && Matches(departed.Card, departed.Ref);

        internal static (Card Card, ObjectRef Ref)? SubjectOf(TriggeredAbility firing) =>
            firing.Definition?.When switch
            {
                TriggerDef.ObjectLeaves when firing.TriggeringObject is TriggeringObject.Departure departed =>
                    (departed.Card, departed.Object),
                TriggerDef.DiesSelf or TriggerDef.LeavesSelf
                    when firing.Source is Permanent source && firing.SourceObject is { } original => (source, original),
                _ => null,
            };

        internal bool Matches(Card card, ObjectRef original)
        {
            if (Test is ObjectFilter.PowerCompared power)
                return ObjectViews.EntrantBodyOf(card, original).Power is { } value && power.Includes(value);

            var current = TrackedObject.OnBattlefield(card, original);
            var last = current is null ? ObjectViews.LastSeen(card, original) : null;
            // CR 111.1, 111.8: being a token stays with the card object; a token cannot return after it leaves.
            if (Test is ObjectFilter.Not { A: ObjectFilter.IsAToken })
                return card is Permanent { IsToken: false } && (current is not null || last is { WasPermanent: true });

            var counters = current?.Counters ?? (last is { WasPermanent: true } ? last.Status.Counters : null);
            return counters is not null && Test switch
            {
                ObjectFilter.WithCounters minimum => minimum.Includes(counters),
                ObjectFilter.Not { A: ObjectFilter.WithCounters minimum } => !minimum.Includes(counters),
                _ => false,
            };
        }
    }
}
