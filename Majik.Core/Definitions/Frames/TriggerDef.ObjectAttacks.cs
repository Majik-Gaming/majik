using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One firing per matching creature declared as an attacker (CR 508.3a, 603.2).</summary>
    public sealed record ObjectAttacks(ObjectFilter What, TriggerPlayer Whose = TriggerPlayer.You, bool Goaded = false) : TriggerDef
    {
        public Affected.AttachedHost? Host { get; init; }
        public bool Another { get; init; }
        public bool SaysWhen { get; init; }
        public AttackedSide Against { get; init; }

        internal override string Words => ObjectAttacksTriggerFamily.Body(this);
        internal override Referent Referent => Referent.TriggeringPermanent;

        internal override Players.Agents.CombatForecastRule CombatForecast => Players.Agents.WatchedAttackValue.Instance;

        internal bool IsSimpleControlled => Whose == TriggerPlayer.You && !Goaded && Host is null
            && !Another && !SaysWhen && Against == AttackedSide.Any;

        internal WatchedSubject Subject => new(What, Whose, Another, Host);

        internal bool Matches(Permanent attacker, object attacked, Permanent? source, Player you,
            ref WatchedSubjectMatches matches) =>
            Includes(attacker, attacked, source, you) && matches.For(Subject, attacker, source, you, atDeclaration: true);

        internal bool Matches(CreatureAttacksEvent attack, Permanent? source, Player you) =>
            Includes(attack.Attacker, attack.DefendingPlayerOrPlaneswalker, source, you)
            && attack.MatchesSubject(Subject, source, you);

        private bool Includes(Permanent attacker, object attacked, Permanent? source, Player you) =>
            Subject.Includes(attacker, source, you) && AttacksSide(attacked, source, you)
            && (!Goaded || Game.Game.GoadersOf(attacker) != 0);

        private bool AttacksSide(object attacked, Permanent? source, Player you)
        {
            var player = attacked as Player;
            if (Against is AttackedSide.YouOrYourPlaneswalker or AttackedSide.OpponentOrTheirPlaneswalker
                && attacked is Permanent permanent && permanent.IsEffectivePlaneswalker())
                player = permanent.Controller;
            return Against switch
            {
                AttackedSide.You or AttackedSide.YouOrYourPlaneswalker => ReferenceEquals(player, you),
                AttackedSide.Opponent or AttackedSide.OpponentOrTheirPlaneswalker => ContextOpponents.AreOpposed(you, player),
                AttackedSide.EnchantedPlayer => player is not null && ReferenceEquals(source?.Enchanted, player),
                _ => true,
            };
        }

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CreatureAttacksEvent>((attack, ability) =>
            {
                var bearer = ability.Source as Permanent;
                var you = Triggers.You(ability, builtFor);
                if (!Matches(attack, bearer, you)) return false;
                if (ability is not TriggeredAbility firing) return true;
                firing.SetTriggeringObject(attack.Subject);
                // "That player" is the one it attacked, also after a reselection (CR 508.7a).
                firing.SetTriggeringPlayer(Against == AttackedSide.Opponent ? attack.DefendingPlayer : null);
                return true;
            });
    }
}
