using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>
    /// "Whenever you sacrifice [a permanent]" (CR 701.21a, 603.10a). The zone service matches the sacrifice
    /// before applying any of the moves, so the filter sees the permanent and its characteristics immediately
    /// before it left. This includes sacrifices redirected to another zone (CR 614.6).
    /// "One or more" groups matching sacrifices in one move batch (CR 603.2c).
    /// </summary>
    public sealed record Sacrifices(ObjectFilter? What, bool Another = false, bool OneOrMore = false,
        string? PrintedReference = null) : TriggerDef
    {
        internal override string Words => SacrificeTriggerFamily.Words(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor)
        {
            var condition = Triggers.OnSacrifice((e, ability) => Matches(e, ability, builtFor));
            return OneOrMore ? new GroupedSacrificeWatch(condition) : new SacrificeWatch(condition);
        }

        private bool Matches(PermanentSacrificedEvent sacrifice, ITriggeredAbility ability, Player builtFor)
        {
            var you = Triggers.You(ability, builtFor);
            if (!ReferenceEquals(sacrifice.SacrificingPlayer, you)
                || (sacrifice.Move?.DepartedCard ?? sacrifice.SacrificedCard) is not Permanent permanent) return false;

            var source = ability.Source as Permanent;
            if (ReferenceEquals(source, permanent) && PrintedReference is not null) return true;
            if (What is null || (Another && ReferenceEquals(source, permanent))) return false;

            // The sacrifice already has these answers, including those of tokens and simultaneous moves.
            if (What is ObjectFilter.HasCardType type) return sacrifice.LkiHasType(type.Type);
            if (What is ObjectFilter.HasCardSubtype subtype) return sacrifice.LkiHasSubtype(subtype.Subtype);
            if (What is ObjectFilter.IsAToken) return sacrifice.WasToken;

            // Compound filters and other characteristics use the settled pre-move view, like other departures.
            var scope = new LiveScope(source, you, permanent.ActiveEffects) { AtDeclaration = true };
            return LiveDefinition.Matches(What, scope, permanent);
        }
    }

    // The definition rebinds the same look-back watch in a fork (CR 603.10a).
    private class SacrificeWatch(ITriggerCondition condition) : ICopiableRulesTrigger
    {
        public Type EventType => condition.EventType;
        ZoneTriggerTiming ITriggerCondition.ZoneTiming => condition.ZoneTiming;
        ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent occurrence) => condition.TimingFor(occurrence);

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability) => condition.Matches(occurrence, ability);
    }

    // CR 603.2c: the trigger manager groups occurrences from the same sacrifice batch.
    private sealed class GroupedSacrificeWatch(ITriggerCondition condition) : SacrificeWatch(condition), IBatchedTriggerCondition;
}
