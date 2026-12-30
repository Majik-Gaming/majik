using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>CR 508.3a, 508.4. The first real declaration this object attacks in on this turn.</summary>
    public sealed record FirstAttacksSelf(string? PrintedReference = null) : TriggerDef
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
            context.Source is Permanent source
            && Holds(source, context.Resolution.SourceObject ?? source.Ref, context.Controller);

        internal override bool Holds(Permanent source, Player you) =>
            Holds(source, source.Ref, you);

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
            firing.Source is Permanent source
            && firing.SourceObject is { } attacker
            && firing.TriggeringAttack?.Attacked is Player
            && Holds(source, attacker, firing.Controller);

        private static bool Holds(Permanent source, ObjectRef attacker, Player controller)
        {
            var game = controller.Game;
            if (game?.Combat is not { } combat) return false;
            if (source.Ref == attacker && source.IsPresentOnBattlefield)
                return Dethrone.AttacksLifeLeader(source.Controller, combat.DefenderOf(source));

            // CR 608.2h. Read the departed object's attack and controller as
            // they were before it left. The defending player's life is current.
            return game.LastKnown(attacker) is { Zone: ZoneType.Battlefield, Controller: { } lastController }
                && Dethrone.AttacksLifeLeader(lastController, combat.DefenderOfRecordedAttack(attacker));
        }
    }
}
