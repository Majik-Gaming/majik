using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Offers the named damage operand and its post-replacement total (CR 120.4b, 120.9).</summary>
internal sealed class WatchedDamageRow : WatchedTriggerEventRow<TriggerDef.WatchedDamage>
{
    internal override string Id => "watched-damage";

    internal override string? PrintedReference(TriggerDef trigger)
    {
        var damage = (TriggerDef.WatchedDamage)trigger;
        return damage.By.Self ?? damage.To.Self;
    }

    internal override IEnumerable<TriggerDef> Examples =>
    [
        new TriggerDef.WatchedDamage(new(DamageSubjectKind.Any),
            new(DamageSubjectKind.Permanent, What: ObjectFilter.Is(CardType.Creature)), DamageFrequency.Recipient, Receiving: true),
        new TriggerDef.WatchedDamage(new(DamageSubjectKind.Source, TriggerPlayer.You),
            new(DamageSubjectKind.Player, TriggerPlayer.AnOpponent), DamageFrequency.Pair, DealtDamage.Noncombat),
    ];

    internal override TriggerOffer Offers(TriggerDef trigger)
    {
        var damage = (TriggerDef.WatchedDamage)trigger;
        var offers = TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken;
        if (!damage.OrTapped)
            offers |= (damage.Receiving, damage.Kind == DealtDamage.Combat) switch
            {
                (true, true) => TriggerOffer.CombatDamageReceivedAmount,
                (true, false) => TriggerOffer.DamageReceivedAmount,
                (false, true) => TriggerOffer.CombatDamageDealtAmount,
                _ => TriggerOffer.DamageDealtAmount,
            };
        if (damage.NamedPermanent is not null)
            offers |= TriggerOffer.Object | TriggerOffer.ObjectController | TriggerOffer.WatchedSubject;
        if (damage.NamedPermanent?.What is ObjectFilter.HasCardType { Type: CardType.Creature } or ObjectFilter.HasCardSubtype)
            offers |= TriggerOffer.BattlefieldCreature | TriggerOffer.DamageDealer;
        if (damage.NamesPlayer)
            offers |= TriggerOffer.Player | (damage.To.Whose == TriggerPlayer.AnOpponent
                ? TriggerOffer.NamedOpponent : TriggerOffer.None);
        else if (damage.NamesDealerController)
        {
            offers |= damage.By.Kind is DamageSubjectKind.Spell or DamageSubjectKind.InstantOrSorcery
                ? TriggerOffer.DamageSourceController | TriggerOffer.DamageSpellController
                : TriggerOffer.DamageSourceController;
            if (damage.To is { Kind: DamageSubjectKind.Player, Whose: TriggerPlayer.You }) offers |= TriggerOffer.Player;
        }
        return offers;
    }

    // CR 104.4b. A permanent that reflects damage to itself, or a watcher of any damage that
    // itself deals damage to its watched side, can repeat without a player taking another action.
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) =>
        trigger is TriggerDef.WatchedDamage { Kind: not DealtDamage.Combat } damage
        && effect.IncludesDamage(hit =>
            damage.Receiving
            ? hit.Recipient is Affected.TriggeringPermanent
                || damage.To.Kind == DamageSubjectKind.Player && hit.Players != DamagedPlayers.None
            : damage.By.Kind is DamageSubjectKind.Self or DamageSubjectKind.Source or DamageSubjectKind.NoncreatureSource
                && !damage.By.Another && damage.By.Whose != TriggerPlayer.AnOpponent && hit.Dealer is null
                && (damage.To.Kind == DamageSubjectKind.Any || hit.Players != DamagedPlayers.None
                    || hit.Recipient is Affected.TriggeringPlayer));

    internal override bool Repeats(TriggerDef trigger, EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        Repeats(trigger, effect)
        || trigger is TriggerDef.WatchedDamage { By.Kind: DamageSubjectKind.Self, Kind: not DealtDamage.Combat }
            && effect.IncludesDamage(hit => hit is { Dealer: null, Recipient: Affected.Target { Slot: var slot } }
                && slot >= 0 && slot < targets.Count && SourceDamagePhrase.MayBeAPlayer(targets[slot]));

    protected override string? SourceIn(TriggerDef.WatchedDamage trigger, DefinitionSourceWriter writer)
    {
        if (Subject(trigger.By) is not { } by || Subject(trigger.To) is not { } to) return null;
        return $"new TriggerDef.WatchedDamage({by}, {to}, DamageFrequency.{trigger.Frequency}, DealtDamage.{trigger.Kind}, "
            + $"Receiving: {Flag(trigger.Receiving)}, Minimum: {trigger.Minimum}, SaysWhen: {Flag(trigger.SaysWhen)}, "
            + $"OrTapped: {Flag(trigger.OrTapped)}, DuringYourTurn: {Flag(trigger.DuringYourTurn)})";

        string? Subject(DamageSubject subject)
        {
            var filter = subject.What is null ? "null" : writer.Filter(subject.What);
            if (filter is null) return null;
            var host = subject.Host?.SourceIn(writer) ?? "null";
            var self = subject.Self is null ? "null" : writer.Self(subject.Self);
            return $"new DamageSubject(DamageSubjectKind.{subject.Kind}, TriggerPlayer.{subject.Whose}, {filter}, "
                + $"{host}, {Flag(subject.Another)}, {self})";
        }

        static string Flag(bool flag) => flag ? "true" : "false";
    }
}
