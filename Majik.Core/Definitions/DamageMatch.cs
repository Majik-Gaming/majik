using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public enum DamageKind { Any, Combat, Noncombat }

public enum DamageEndpointKind
{
    Any, Filtered, Self, Target, FilteredExceptTarget, FilteredByTargetController, ChosenSource,
    Players, You, YouAndFiltered, Opponent, OpponentOrTheirPermanent,
    Attached, Spell, BlockingSelf, BlockedBySelf, Permanent, SpellTargetingSelf, YouAndSelf,
}

public enum DamagePairRelation { Any, DifferentAndShareColor }

/// <summary>One end of the damage event (CR 120.1). A filter is live; a named object is bound at resolution.</summary>
public sealed record DamageEndpoint(DamageEndpointKind Kind, ObjectFilter? Filter = null, int Slot = 0)
{
    public static DamageEndpoint Any { get; } = new(DamageEndpointKind.Any);
}

/// <summary>CR 609.7b, 611.2c. Damage selected by kind and by the current or last-known qualities of its endpoints.
/// "To and dealt by" matches either end (CR 615.1).</summary>
public sealed partial record DamageMatch(DamageEndpoint From, DamageEndpoint To, DamageKind Kind = DamageKind.Any, bool EitherEnd = false)
{
    public DamagePairRelation Relation { get; init; }

    internal bool RequiresCreatureSource => !EitherEnd && From.Filter is { } filter && NeedsCreature(filter);

    internal bool Matches(DamageIntent intent, in DamageMatchBindings bindings) =>
        (Kind == DamageKind.Any || (Kind == DamageKind.Combat) == intent.IsCombatDamage)
        && (EitherEnd
            ? MatchesSource(From, intent, bindings) || MatchesRecipient(To, intent, bindings)
            : MatchesSource(From, intent, bindings) && MatchesRecipient(To, intent, bindings))
        && (Relation == DamagePairRelation.Any || Relation == DamagePairRelation.DifferentAndShareColor
            && intent.TargetPermanent is { } recipient && SourceReference(intent) != recipient.Ref
            && intent.SourceColors.Overlaps(CurrentCharacteristics.Colors(recipient)));

    private static bool MatchesSource(DamageEndpoint endpoint, DamageIntent intent, in DamageMatchBindings bindings)
    {
        if (endpoint.Kind == DamageEndpointKind.Any) return true;
        var source = intent.SourceInfo?.Source ?? intent.Source;
        var sourceRef = SourceReference(intent);
        var named = new DamageObject(sourceRef, source as Player);
        var matches = endpoint.Kind switch
        {
            DamageEndpointKind.Filtered => true,
            DamageEndpointKind.Self => sourceRef is { } id && id == bindings.Self,
            DamageEndpointKind.Attached => sourceRef is { } host && host == CurrentHost(bindings)?.Ref,
            DamageEndpointKind.Spell => intent.SourceIsSpell,
            DamageEndpointKind.SpellTargetingSelf => intent.SourceIsSpell && bindings.Self is { } self
                && (intent.Proposal?.SpellTarget is Permanent target && target.Ref == self
                    || DamageSourceScope.Current is Spell spell && ReferenceEquals(spell.Card, source) && Targets(spell, self)),
            DamageEndpointKind.Permanent => intent.SourceInfo?.LastKnown is { } past
                ? past.WasPermanent : source is Permanent { IsPresentOnBattlefield: true },
            // CR 506.4, 509.1g. These relations describe the current combat, even for noncombat damage.
            DamageEndpointKind.BlockingSelf => source is Permanent { IsPresentOnBattlefield: true } blocker
                && blocker.Ref == sourceRef && bindings.Anchor is { } attack
                && IsBlocking(intent, blocker, attack),
            DamageEndpointKind.BlockedBySelf => source is Permanent { IsPresentOnBattlefield: true } attacker
                && attacker.Ref == sourceRef && bindings.Anchor is { } block
                && IsBlocking(intent, block, attacker),
            DamageEndpointKind.Target => bindings.Sources?.Contains(named) == true,
            DamageEndpointKind.FilteredExceptTarget => bindings.Sources?.Contains(named) != true,
            DamageEndpointKind.FilteredByTargetController => bindings.Sources?.Contains(new(null, intent.SourceController)) == true,
            DamageEndpointKind.ChosenSource => bindings.Chosen?.IsSourceOf(intent, endpoint.Filter) == true,
            _ => false,
        };
        return matches && (endpoint.Kind == DamageEndpointKind.ChosenSource || endpoint.Filter is not { } filter
            || MatchesSourceFilter(filter, intent, sourceRef, bindings));
    }

    private static bool IsBlocking(DamageIntent intent, Permanent blocker, Permanent attacker) =>
        intent.Proposal is { Attacker: { } proposed } forecast
            ? proposed == attacker && forecast.Blocker == blocker
            : CombatStatus.Of(attacker)?.IsBlocking(blocker, attacker.Ref) == true;

    private static bool Targets(Spell spell, ObjectRef recipient)
    {
        for (var i = 0; i < spell.ChosenTargets.Count; i++)
            if (spell.AnnouncedTargetAt(i).Object == recipient) return true;
        return false;
    }

    internal static ObjectRef? SourceReference(DamageIntent intent) =>
        intent.SourceInfo?.Object ?? ((intent.SourceInfo?.Source ?? intent.Source) is Card card
            ? DamageSourceScope.Current is Spell spell && ReferenceEquals(spell.Card, card)
                ? DamageSourceChoice.SpellObject(card, spell) : card.Ref
            : (ObjectRef?)null);

    private static bool MatchesRecipient(DamageEndpoint endpoint, DamageIntent intent, in DamageMatchBindings bindings)
    {
        var player = intent.TargetPlayer;
        var permanent = intent.TargetPermanent;
        return endpoint.Kind switch
        {
            DamageEndpointKind.Any => true,
            DamageEndpointKind.Players => player is not null,
            DamageEndpointKind.You => ReferenceEquals(player, bindings.You),
            DamageEndpointKind.YouAndSelf => ReferenceEquals(player, bindings.You) || permanent is not null && permanent.Ref == bindings.Self,
            DamageEndpointKind.Opponent => ObjectFilter.MatchesController(ObjectFilter.AnOpponentControls, bindings.You, player),
            DamageEndpointKind.OpponentOrTheirPermanent =>
                ObjectFilter.MatchesController(ObjectFilter.AnOpponentControls, bindings.You, intent.RecipientController),
            DamageEndpointKind.Self => permanent is not null && permanent.Ref == bindings.Self,
            DamageEndpointKind.Attached => permanent is not null && ReferenceEquals(permanent, CurrentHost(bindings)),
            DamageEndpointKind.Target => bindings.Recipients?.Contains(new(permanent?.Ref, player)) == true,
            DamageEndpointKind.YouAndFiltered when ReferenceEquals(player, bindings.You) => true,
            DamageEndpointKind.Filtered or DamageEndpointKind.YouAndFiltered when permanent is { IsPresentOnBattlefield: true } =>
                endpoint.Filter is not { } filter || LiveDefinition.Matches(filter,
                    new LiveScope(bindings.Anchor, bindings.You, permanent.ActiveEffects)
                    { SourceHasLeft = bindings.Anchor?.Ref != bindings.Self, ProposedAttacker = intent.Proposal?.Attacker }, permanent),
            _ => false,
        };
    }

    private static Permanent? CurrentHost(in DamageMatchBindings bindings) =>
        bindings.Anchor?.AttachedTo is { IsPresentOnBattlefield: true } host && host.IsEffectivelyCreature() ? host : null;

    // CR 109.2 and 112.1. "Creature" means a permanent, and "instant or sorcery spell" means an object on the stack.
    private static bool MatchesSourceFilter(ObjectFilter filter, DamageIntent intent, ObjectRef? source, in DamageMatchBindings bindings)
    {
        var qualities = (object?)intent.SourceInfo ?? intent.Source;
        var last = intent.SourceInfo?.LastKnown;
        var sourceObject = intent.SourceInfo?.Source ?? intent.Source;
        return filter switch
        {
            ObjectFilter.AnyObject => true,
            ObjectFilter.ControlledByYou or ObjectFilter.ControlledByAnOpponent =>
                ObjectFilter.MatchesController(filter, bindings.You, intent.SourceController),
            ObjectFilter.NotTheSource => source != bindings.Self,
            ObjectFilter.HasCardType { Type: CardType.Creature } => intent.SourceIsCreature,
            ObjectFilter.HasCardType { Type: CardType.Instant or CardType.Sorcery } when !intent.SourceIsSpell => false,
            ObjectFilter.HasCardType type => ProtectionQuality.Characteristics.Types(qualities).Contains(type.Type),
            ObjectFilter.HasCardSubtype subtype => ProtectionQuality.Characteristics.Subtypes(qualities).Contains(subtype.Subtype),
            ObjectFilter.HasColor color => ProtectionQuality.Characteristics.Colors(qualities).Contains(color.Color),
            ObjectFilter.And(var a, var b) => MatchesSourceFilter(a, intent, source, bindings) && MatchesSourceFilter(b, intent, source, bindings),
            ObjectFilter.Or(var a, var b) => MatchesSourceFilter(a, intent, source, bindings) || MatchesSourceFilter(b, intent, source, bindings),
            ObjectFilter.Not(var inner) => !MatchesSourceFilter(inner, intent, source, bindings),
            // CR 509.1h: an attacker remains blocked even if the packet is assigned past its blockers.
            ObjectFilter.IsBlockedNow when intent.Proposal is { Attacker: { } attacker } proposal && sourceObject == attacker =>
                proposal.WasBlocked ?? (proposal.Blocker is not null),
            ObjectFilter.IsUnblockedNow when intent.Proposal is { Attacker: { } attacker } proposal && sourceObject == attacker =>
                !(proposal.WasBlocked ?? (proposal.Blocker is not null)),
            _ when last is not null => MatchesLastPermanent(filter, last, intent.SourceIsCreature),
            _ when sourceObject is Permanent { IsPresentOnBattlefield: true } permanent =>
                LiveDefinition.Matches(filter, new LiveScope(bindings.Anchor, bindings.You, permanent.ActiveEffects)
                { ProposedAttacker = intent.Proposal?.Attacker }, permanent),
            _ => false,
        };
    }

    private static bool MatchesLastPermanent(ObjectFilter filter, ObjectSnapshot last, bool creature) => filter switch
    {
        ObjectFilter.PowerCompared power => creature && power.Includes(last.Power),
        ObjectFilter.WithCounters { Kind: { } kind } counters => last.Status.Counters.Count(kind) >= counters.AtLeast,
        ObjectFilter.WithCounters counters => last.Status.Counters.Total >= counters.AtLeast,
        ObjectFilter.WithKeyword { Keyword: "Flying" } => last.DamageCharacteristics?.Has(DamageSourceFacts.Flying) == true,
        ObjectFilter.WithKeyword { Keyword: "Trample" } => last.DamageCharacteristics?.Has(DamageSourceFacts.Trample) == true,
        ObjectFilter.WithKeyword { Keyword: "First strike" } => last.DamageCharacteristics?.Has(DamageSourceFacts.FirstStrike) == true,
        ObjectFilter.WithAttached { Attachment: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Aura } } =>
            last.DamageCharacteristics?.Has(DamageSourceFacts.Enchanted) == true,
        ObjectFilter.IsAttackingNow => last.DamageCharacteristics?.Has(DamageSourceFacts.Attacking) == true,
        ObjectFilter.IsBlockedNow => last.DamageCharacteristics?.Has(DamageSourceFacts.Blocked) == true,
        ObjectFilter.IsUnblockedNow => last.DamageCharacteristics?.Has(DamageSourceFacts.Unblocked) == true,
        _ => false,
    };

    internal static bool SupportsSourceFilter(ObjectFilter filter) => filter switch
    {
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasColor
            or ObjectFilter.ControlledByYou or ObjectFilter.ControlledByAnOpponent or ObjectFilter.NotTheSource
            or ObjectFilter.PowerCompared or ObjectFilter.WithCounters or ObjectFilter.IsAttackingNow
            or ObjectFilter.IsBlockedNow or ObjectFilter.IsUnblockedNow
            or ObjectFilter.WithKeyword { Keyword: "Flying" or "Trample" or "First strike" }
            or ObjectFilter.WithAttached { Attachment: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Aura } } => true,
        ObjectFilter.And(var left, var right) => SupportsSourceFilter(left) && SupportsSourceFilter(right),
        ObjectFilter.Or(var left, var right) => SupportsSourceFilter(left) && SupportsSourceFilter(right),
        ObjectFilter.Not(var operand) => SupportsSourceFilter(operand),
        _ => false,
    };

    private static bool NeedsCreature(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature } => true,
        ObjectFilter.And(var left, var right) => NeedsCreature(left) || NeedsCreature(right),
        ObjectFilter.Or(var left, var right) => NeedsCreature(left) && NeedsCreature(right),
        _ => false,
    };
}

internal readonly record struct DamageObject(ObjectRef? Object, Player? Player);

internal readonly record struct DamageMatchBindings(
    Player You, ObjectRef? Self = null, Permanent? Anchor = null,
    ImmutableHashSet<DamageObject>? Sources = null, ImmutableHashSet<DamageObject>? Recipients = null,
    DamageSourceChoice? Chosen = null);
