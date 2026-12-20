using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>CR 508.3a, 508.4. The first real declaration this object attacks in on this turn.</summary>
    public sealed record FirstAttacksSelf : TriggerDef
    {
        internal override string Words => "attacks for the first time each turn";
        internal override Referent Referent => Referent.Source;
        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CreatureAttacksEvent>((attack, _) =>
                ReferenceEquals(attack.Attacker, source) && attack.FirstDeclarationOfTurn);
    }
}

public abstract partial record ConditionDef
{
    /// <summary>CR 603.4. The same source is attacking a player with the highest life total.</summary>
    public sealed record AttackingMostLifePlayer : ConditionDef
    {
        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("This condition is read from the firing's attacking source.");

        internal override bool Holds(EffectContext context) =>
            !context.SourceHasLeft && context.Source is Permanent source && Holds(source, context.Controller);

        internal override bool Holds(Permanent source, Player you) =>
            Dethrone.AttacksLifeLeader(source, CombatStatus.Of(source)?.DefenderOf(source));

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
            firing.Source is Permanent source
            && firing.SourceObject == source.Ref
            && firing.TriggeringAttack?.Attacked is Player
            && Holds(source, firing.Controller);
    }
}
