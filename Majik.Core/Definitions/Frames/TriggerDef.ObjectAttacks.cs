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
    public enum AttackedSide
    {
        Any,
        You,
        YouOrYourPlaneswalker,
        Opponent,
        OpponentOrTheirPlaneswalker,
        EnchantedPlayer,
    }

    /// <summary>One firing per matching creature declared as an attacker (CR 508.3a, 603.2).</summary>
    public sealed record ObjectAttacks(ObjectFilter What, TriggerPlayer Whose = TriggerPlayer.You, bool Goaded = false) : TriggerDef
    {
        public Affected.AttachedHost? Host { get; init; }
        public bool Another { get; init; }
        public bool SaysWhen { get; init; }
        public AttackedSide Against { get; init; }

        internal override string Words => ObjectAttacksTriggerFamily.Body(this);
        internal override Referent Referent => Referent.TriggeringPermanent;

        internal WatchedSubject Subject => new(What, Whose, Another, Host);

        internal bool Matches(Permanent attacker, object attacked, Permanent? source, Player you) =>
            Includes(attacker, attacked, source, you) && Subject.MatchesFilter(attacker, source, you, atDeclaration: true);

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
                var attacker = attack.Attacker;
                var bearer = ability.Source as Permanent;
                var you = Triggers.You(ability, builtFor);
                if (!Includes(attacker, attack.DefendingPlayerOrPlaneswalker, bearer, you)
                    || !attack.MatchesSubject(Subject, bearer, you)) return false;
                if (ability is TriggeredAbility firing)
                    firing.SetWatchedEvent(attack.Snapshot, Against == AttackedSide.Opponent);
                return true;
            });
    }
}
