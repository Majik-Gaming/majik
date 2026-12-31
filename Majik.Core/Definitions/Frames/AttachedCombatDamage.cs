using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>The damage an event is about (CR 120.3, 510.2).</summary>
public enum DealtDamage
{
    /// <summary>"... deals combat damage ...".</summary>
    Combat,

    /// <summary>"... deals damage ...": combat damage and any other.</summary>
    Any,

    /// <summary>Damage dealt outside the combat damage step.</summary>
    Noncombat,
}

public abstract partial record TriggerDef
{
    /// <summary>The attached creature's damage to a player, once for each player it is dealt to at once (CR 603.2c). The
    /// attachment's controller owns the trigger (CR 301.5f, 303.4m, 510.2, 603.3a), regardless of the creature's
    /// controller, and an opponent is theirs (CR 102.3).</summary>
    public sealed record AttachedCreatureHitsAPlayer : TriggerDef
    {
        public AttachedCreatureHitsAPlayer(Attachment attachment, DealtDamage damage = DealtDamage.Combat,
            TriggerPlayer damaged = TriggerPlayer.APlayer, CombatHitRecipient recipient = CombatHitRecipient.Player)
        {
            if (damage is not (DealtDamage.Combat or DealtDamage.Any)) throw new ArgumentOutOfRangeException(nameof(damage));
            if (damaged is not (TriggerPlayer.APlayer or TriggerPlayer.AnOpponent))
                throw new ArgumentOutOfRangeException(nameof(damaged));
            if (recipient != CombatHitRecipient.Player
                && (damage != DealtDamage.Combat || damaged != TriggerPlayer.APlayer
                    || recipient is not (CombatHitRecipient.DefendingPlayer or CombatHitRecipient.PlayerOrBattle)))
                throw new ArgumentOutOfRangeException(nameof(recipient));
            Recipient = recipient;
            Attachment = attachment;
            Damage = damage;
            Damaged = damaged;
        }

        public Attachment Attachment { get; }

        public DealtDamage Damage { get; }

        public TriggerPlayer Damaged { get; }

        public CombatHitRecipient Recipient { get; }

        internal override string Words => AttachedCombatDamageTriggerFamily.WordsOf(this);

        // CR 301.5f, 303.4m: the attached creature deals the damage named by this instruction.
        internal override Referent ReferentInInstruction(string words) =>
            words.Contains("that much damage to ", StringComparison.Ordinal)
            && words.EndsWith(" that player controls", StringComparison.Ordinal)
            ? Referent.TriggeringPermanent : Referent;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Damage == DealtDamage.Combat
            ? new EventTriggerCondition<CombatDamageDealtEvent>((hit, ability) => Hits(hit, ability, builtFor))
            : new EventTriggerCondition<DamageDealtEvent>((hit, ability) => Hits(hit, ability, builtFor));

        private bool Hits(DamageDealtEvent hit, ITriggeredAbility ability, Player builtFor)
        {
            if (hit.Amount <= 0
                || ability is not TriggeredAbility firing || ability.Source is not Permanent attachment
                || attachment.AttachedTo is not Permanent host || !hit.WasDealtBy(host)
                || Attachment == Attachment.Equipped && !host.IsEffectivelyCreature()
                || !Recipient.Matches(Damaged, Triggers.You(ability, builtFor), attachment,
                    hit.TargetPlayer, hit.TargetCard as Permanent)
                // CR 506.2a: a redirected hit is only "to defending player" when that player was attacked.
                || Recipient == CombatHitRecipient.DefendingPlayer && !ReferenceEquals(
                    Combat.CombatStatus.Of(host.Controller)?.DefendingPlayerOf(host), hit.TargetPlayer))
                return false;
            if (firing.Definition?.Effect is EffectDef.DealDamage { Dealer: Affected.TriggeringPermanent })
                firing.SetTriggeringObject(host);
            if (Recipient.NamesPlayer() && hit.TargetPlayer is { } damaged)
                firing.SetTriggeringPlayer(damaged);
            firing.SetTriggeringAmount(hit.Amount);
            return true;
        }
    }
}
