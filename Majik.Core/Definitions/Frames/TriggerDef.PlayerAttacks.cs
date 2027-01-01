using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>
    /// "Whenever you attack", "Whenever you attack with two or more [creatures]" and "Whenever one or more [creatures] you
    /// control attack" (CR 508.1, 508.3, 603.2): once for a declaration of attackers, however many creatures it names and
    /// whatever they attack. It reads the declaration as it is made, so a creature put onto the battlefield attacking is not
    /// counted (CR 508.4), and a creature that stops attacking later changes nothing. "You" is the ability's controller as
    /// it triggers (CR 603.3a).
    /// </summary>
    /// <param name="With">What the counted attackers are; null for "you attack", which counts none.</param>
    /// <param name="AtLeast">"N or more" of them.</param>
    /// <param name="ByCreatures">The creatures are the printed subject: "one or more [creatures] you control attack".</param>
    public sealed record PlayerAttacks(ObjectFilter? With = null, int AtLeast = 1, bool ByCreatures = false) : TriggerDef
    {
        /// <summary>"Whenever one or more [creatures] attack": any player's declaration, not "yours" only (CR 508.1).</summary>
        public bool ByAnyPlayer { get; init; }

        /// <summary>"Whenever one or more goaded creatures attack" (CR 508.1m, 701.15).</summary>
        public bool Goaded { get; init; }

        /// <summary>"Whenever an opponent attacks with creatures" (CR 508.3): one firing names the declaration.</summary>
        public bool ByOpponent { get; init; }

        /// <summary>CR 508.3b. The attached player was declared as a direct defender.</summary>
        public bool AgainstEnchantedPlayer { get; init; }

        /// <summary>Checked as the attack is declared (CR 508.3, 603.2).</summary>
        public ConditionDef? While { get; init; }

        internal override Referent Referent => ByOpponent || AgainstEnchantedPlayer ? Referent.TriggeringPlayer : Referent.None;

        internal override string Words => AgainstEnchantedPlayer ? "enchanted player is attacked"
            : ByOpponent ? "an opponent attacks with creatures"
            : Goaded ? "goaded creatures attack"
            : With is null ? "you attack" : ByAnyPlayer ? "creatures attack"
            : ByCreatures ? "creatures you control attack" : "you attack with creatures";

        internal override ITriggerCondition Bind(ICard source, Player builtFor)
        {
            var qualifies = While?.BindTriggerCheck();
            return new EventTriggerCondition<AttackersDeclaredEvent>((declaration, ability) =>
            {
                if (AgainstEnchantedPlayer)
                {
                    if (ability is not TriggeredAbility { Source: Permanent { Enchanted: Player { IsInGame: true } attacked } } hit
                        || !declaration.AttackedPlayer(attacked.Id)) return false;
                    hit.SetTriggeringPlayer(attacked);
                    return true;
                }
                var you = Triggers.You(ability, builtFor);
                if (ByOpponent)
                {
                    var combat = declaration.Combat;
                    var attacker = combat.AttackingPlayer;
                    if (!combat.Game.AreOpponents(you.Id, attacker.Id) || attacker.HasLost
                        || ability is not TriggeredAbility firing || declaration.DeclaredObjects.Count == 0)
                        return false;

                    firing.SetTriggeringPlayer(attacker);
                    firing.SetTriggeringObjects(declaration.DeclaredObjects);
                    return true;
                }
                if (!ByAnyPlayer && !ReferenceEquals(declaration.Combat.AttackingPlayer, you)) return false;
                if (Goaded && !declaration.HasGoadedAttacker) return false;
                if (qualifies is not null && (ability is not TriggeredAbility firingWhile || !qualifies(firingWhile))) return false;
                var firingAttack = ability as TriggeredAbility;
                var effect = firingAttack?.Definition?.Effect;
                var collect = effect is not null && TurnChangeRows.Of(effect) is { Who: Affected.DeclaredAttackers };
                var amount = effect is not null && (effect.EventAmountNeeds & TriggerOffer.AttackersAmount) != 0;
                if (!collect && !amount && (Goaded || With is null)) return true;

                var watched = With is { } filter ? new WatchedSubject(filter, TriggerPlayer.APlayer, false, null) : (WatchedSubject?)null;
                return new DeclaredAttackCount(AtLeast, watched, Goaded: Goaded).TryBind(declaration.DeclaredObjects,
                    ability.Source as Permanent, you, required: null, firingAttack, collect, amount: amount || !collect && With is not null && !Goaded);
            });
        }
    }
}
