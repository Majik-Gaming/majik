using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public enum DamageSubjectKind { Any, Permanent, Player, Self, Source, Spell, InstantOrSorcery, NoncreatureSource, PermanentsAndPlayers }
public enum DamageFrequency { Recipient, Dealer, Pair, Event }

/// <summary>The printed object or player at either end of a damage occurrence (CR 120.7).</summary>
public sealed record DamageSubject(DamageSubjectKind Kind, TriggerPlayer Whose = TriggerPlayer.APlayer,
    ObjectFilter? What = null, Affected.AttachedHost? Host = null, bool Another = false, string? Self = null) : IDefinitionData;

public abstract partial record TriggerDef
{
    /// <summary>Positive damage grouped by the subject of the printed clause (CR 120.4b, 120.8, 120.9, 603.2c).</summary>
    public sealed record WatchedDamage(DamageSubject By, DamageSubject To, DamageFrequency Frequency,
        DealtDamage Kind = DealtDamage.Any, bool Receiving = false, int Minimum = 1, bool SaysWhen = false,
        bool OrTapped = false, bool DuringYourTurn = false) : TriggerDef
    {
        internal override string Words => WatchedDamageTriggerFamily.Body(this);
        internal override Referent Referent => NamedPermanent is null ? Referent.None : Referent.TriggeringPermanent;
        internal override bool NamesTokenCreator => true;
        internal override bool SupportsOnceEachTurn => DuringYourTurn;

        // CR 608.2h: "equipped creature deals damage to a creature" distinguishes the already named
        // equipment bearer from the newly named recipient ("that creature").
        internal bool NamesRecipient => To.Kind == DamageSubjectKind.Permanent
            && (Frequency == DamageFrequency.Recipient || Frequency == DamageFrequency.Pair && (Receiving || By.Host is not null));

        internal DamageSubject? NamedPermanent => NamesRecipient ? To
            : !Receiving && Frequency is DamageFrequency.Dealer or DamageFrequency.Pair && By.Kind == DamageSubjectKind.Permanent
                ? By : null;

        // "Damage to you" names no player: a "that player" after it is whoever dealt it.
        internal bool NamesPlayer => To.Kind == DamageSubjectKind.Player && To.Whose != TriggerPlayer.You
            && Frequency is DamageFrequency.Pair or DamageFrequency.Recipient;
        internal bool NamesDealerController => Frequency is DamageFrequency.Pair or DamageFrequency.Dealer
            && By.Kind is DamageSubjectKind.Source or DamageSubjectKind.Spell or DamageSubjectKind.InstantOrSorcery;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new DamageWatch(this);

        internal bool Matches(in WatchedDamageHit hit, Permanent? watcher, Player you,
            ref WatchedSubjectMatches dealers, ref WatchedSubjectMatches recipients) =>
            (Kind == DealtDamage.Any || hit.Combat == (Kind == DealtDamage.Combat))
            && (!DuringYourTurn || you.Game?.Services.Effects.ActivePlayer == you)
            && Includes(To, hit.Recipient, hit.RecipientObject, null, watcher, you, ref recipients)
            && Includes(By, hit.Dealer, hit.DealerObject, hit.Info, watcher, you, ref dealers);

        private static bool Includes(DamageSubject subject, object? operand, ObjectRef? reference, DamageSourceInfo? info,
            Permanent? watcher, Player you, ref WatchedSubjectMatches cache)
        {
            var card = operand as Card;
            var lastKnown = info?.LastKnown;
            var controller = info is null ? operand as Player ?? card?.Controller : info.Controller;
            var isCurrent = lastKnown is null && (reference is null || card?.Ref == reference);
            if (subject.Another && (operand is Player ? ReferenceEquals(you, operand) : ReferenceEquals(watcher, operand) && isCurrent)) return false;

            if (subject.Kind == DamageSubjectKind.Permanent && isCurrent && operand is Permanent { IsPresentOnBattlefield: true } permanent)
            {
                var watched = new WatchedSubject(subject.What ?? ObjectFilter.Any, subject.Whose, subject.Another, subject.Host);
                return watched.Includes(permanent, watcher, you) && cache.For(watched, permanent, watcher, you);
            }

            if (subject.Whose == TriggerPlayer.You && !ReferenceEquals(controller, you)
                || subject.Whose == TriggerPlayer.AnOpponent && !ContextOpponents.AreOpposed(you, controller))
                return false;

            var isSpell = reference is { IsSpellCopy: true }
                || (lastKnown is null ? card?.Zone == ZoneType.Stack : lastKnown.Zone == ZoneType.Stack);
            return subject.Kind switch
            {
                DamageSubjectKind.Any or DamageSubjectKind.PermanentsAndPlayers => true,
                DamageSubjectKind.Player => operand is Player,
                DamageSubjectKind.Self => ReferenceEquals(watcher, operand) && isCurrent,
                DamageSubjectKind.Permanent => subject.Host is null && lastKnown is { WasPermanent: true }
                    && (subject.What is null || lastKnown.DamageCharacteristics is { } old && PreviouslyMatched(subject.What, old)),
                DamageSubjectKind.Source => operand is ICard or Emblem &&
                    (subject.What is null || lastKnown?.DamageCharacteristics is { } sourceOld && PreviouslyMatched(subject.What, sourceOld)
                        || lastKnown is null && card is not null && LiveDefinition.Matches(subject.What,
                            new LiveScope(watcher, you, (card as Permanent)?.ActiveEffects), card)),
                // CR 109.2c. A source is an object in any zone, so a creature card in a graveyard is a creature source.
                DamageSubjectKind.NoncreatureSource => operand is ICard or Emblem && !(lastKnown is null
                    ? card is not null && CurrentCharacteristics.HasType(card, CardType.Creature)
                    : lastKnown.DamageCharacteristics?.Types.Contains(CardType.Creature) == true),
                DamageSubjectKind.Spell => isSpell,
                DamageSubjectKind.InstantOrSorcery => isSpell && (lastKnown is null
                    ? card is not null && (CurrentCharacteristics.HasType(card, CardType.Instant)
                        || CurrentCharacteristics.HasType(card, CardType.Sorcery))
                    : lastKnown.DamageCharacteristics is { } spell
                        && (spell.Types.Contains(CardType.Instant) || spell.Types.Contains(CardType.Sorcery))),
                _ => false,
            };
        }

        /// <summary>CR 608.2h. Whether a departed dealer's last known information answers this filter.</summary>
        internal static bool AnswersForDeparted(ObjectFilter? filter) => filter switch
        {
            null or ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype
                or ObjectFilter.HasColor => true,
            ObjectFilter.And pair => AnswersForDeparted(pair.A) && AnswersForDeparted(pair.B),
            ObjectFilter.Or pair => AnswersForDeparted(pair.A) && AnswersForDeparted(pair.B),
            ObjectFilter.Not(var inner) => AnswersForDeparted(inner),
            _ => false,
        };

        private static bool PreviouslyMatched(ObjectFilter filter, DamageSourceCharacteristics old) => filter switch
        {
            ObjectFilter.AnyObject => true,
            ObjectFilter.HasCardType type => old.Types.Contains(type.Type),
            ObjectFilter.HasCardSubtype subtype => old.Subtypes.Contains(subtype.Subtype),
            ObjectFilter.HasColor color => old.Colors.Contains(color.Color),
            ObjectFilter.And pair => PreviouslyMatched(pair.A, old) && PreviouslyMatched(pair.B, old),
            ObjectFilter.Or pair => PreviouslyMatched(pair.A, old) || PreviouslyMatched(pair.B, old),
            ObjectFilter.Not(var inner) => !PreviouslyMatched(inner, old),
            _ => throw new NotSupportedException($"Cannot match {filter.GetType().Name} against a departed damage source."),
        };
    }

    private sealed class DamageWatch(WatchedDamage words) : ICopiableRulesTrigger
    {
        public Type EventType => words.OrTapped ? typeof(PermanentTappedEvent) : typeof(WatchedDamageOccurrence);

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability)
        {
            if (ability is not TriggeredAbility firing) return false;
            if (occurrence is WatchedDamageOccurrence damage)
            {
                firing.SetTriggeringPlayer(damage.Player);
                if (damage.Source is { } source) firing.SetTriggeringDamageSource(source);
                if (damage.Named is Card named && damage.NamedObject is { } reference)
                    firing.SetTriggeringObject(named, reference);
                return true;
            }
            if (words.OrTapped && occurrence is PermanentTappedEvent tap && firing.ControllerNow() is { } you
                && words.To.Host is { } host && new WatchedSubject(words.To.What ?? ObjectFilter.Any,
                    words.To.Whose, words.To.Another, host).Matches(tap.Permanent, ability.Source as Permanent, you))
            {
                firing.SetTriggeringObject(tap.Permanent);
                return true;
            }
            return false;
        }
    }
}
