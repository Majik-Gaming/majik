using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>The sole creature declared in combat or against the specified player (CR 506.5, 508.3a, 508.4).</summary>
    public sealed record AttacksAlone(ObjectAttacks Subject, bool DirectPlayer = false) : TriggerDef
    {
        public string? PrintedReference { get; init; }
        public bool OrSubject { get; init; }

        internal bool IsSelf => PrintedReference is not null && !OrSubject;
        internal override string? PrintedSourceReference => PrintedReference;
        internal override Referent Referent => IsSelf ? Referent.Source : Referent.TriggeringPermanent;

        internal override Players.Agents.CombatForecastRule CombatForecast => Players.Agents.DeclaredGroupValue.Instance;

        internal override string Words => AttacksAloneTriggerFamily.Body(this);

        internal bool Counts(object target, int total, int direct) => DirectPlayer
            ? target is Player && DeclaredAttackCount.Alone.Accepts(direct)
            : DeclaredAttackCount.Alone.Accepts(total);

        private bool MatchesSelf(Permanent attacker, Permanent? source) =>
            PrintedReference is not null && source is not null && attacker.Ref == source.Ref;

        internal bool Matches(Permanent attacker, object target, Permanent? source, Player you,
            ref WatchedSubjectMatches matches) =>
            MatchesSelf(attacker, source) || !IsSelf && Subject.Matches(attacker, target, source, you, ref matches);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CreatureAttacksEvent>((attack, ability) =>
            {
                var target = attack.DefendingPlayerOrPlaneswalker;
                var direct = attack.DirectDeclaredCount == 0 ? attack.DeclaredCount : attack.DirectDeclaredCount;
                if (!Counts(target, attack.DeclaredCount, direct))
                    return false;
                var bearer = ability.Source as Permanent;
                var you = Triggers.You(ability, builtFor);
                if (!MatchesSelf(attack.Attacker, bearer) && (IsSelf || !Subject.Matches(attack, bearer, you))) return false;
                if (ability is TriggeredAbility firing) firing.SetTriggeringObject(attack.Subject);
                return true;
            });
    }
}
