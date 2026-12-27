using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>At least <paramref name="Minimum"/> of the declared attackers are attacking you or planeswalkers
    /// you control (CR 508.3–4, 508.7, 603.4).</summary>
    public sealed record DeclaredAttackersAgainstYou(int Minimum) : ConditionDef
    {
        internal override bool AsksTheEventObject => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("The condition needs the original attack declaration.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
        {
            var you = firing.Controller;
            var combat = (firing.EventForTriggerCheck as AttackersDeclaredEvent)?.Combat ?? you.Game?.Combat;
            if (combat is null || firing.TriggeringPlayer is not { HasLost: false } opponent
                || combat.AttackingPlayerId != opponent.Id || you.HasLost || Minimum < 1
                || firing.TriggeringObjects.Count < Minimum) return false;

            var cohort = new HashSet<ObjectRef>(firing.TriggeringObjects.Count);
            foreach (var creature in firing.TriggeringObjects)
                if (creature.OnTheBattlefield is not null) cohort.Add(creature.Object);

            var needed = Minimum;
            foreach (var attack in combat.AttackRecords)
                if (attack.Declared && cohort.Contains(attack.Attacker) && AttacksYou(attack.Target, you) && --needed == 0)
                    return true;
            return false;
        };

        private static bool AttacksYou(AttackTarget target, Player you)
        {
            if (target.IsBattle || target.DefendingPlayer != you.Id) return false;
            if (target.Permanent is not { } reference) return true;
            foreach (var card in you.Zones.Battlefield.CardsView)
                if (card is Permanent permanent && permanent.Ref == reference)
                    return permanent.Controller == you && CurrentCharacteristics.HasType(permanent, CardType.Planeswalker);
            return false;
        }
    }
}
