using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

[Flags]
internal enum DamageSourceFacts : byte
{
    None = 0, Attacking = 1, Blocked = 2, Unblocked = 4, Flying = 8, Trample = 16, FirstStrike = 32, Enchanted = 64,
}

/// <summary>CR 608.2b, 608.2h, 702.16. The effective qualities saved when a source leaves the battlefield.</summary>
internal readonly record struct DamageSourceCharacteristics(
    ImmutableHashSet<CardType> Types,
    ImmutableHashSet<CardSubtype> Subtypes,
    ImmutableHashSet<CardSupertype> Supertypes,
    ImmutableHashSet<ManaColor> Colors,
    int ManaValue, DamageSourceFacts Facts = DamageSourceFacts.None)
{
    internal bool Has(DamageSourceFacts fact) => (Facts & fact) != 0;
}

/// <summary>
/// #3991 — CR 120.1 / 609.7: the source of damage dealt while a spell or
/// ability resolves. <see cref="Services.StackResolver"/> enters a scope for
/// the object it resolves and restores the previous one in a <c>finally</c>,
/// so a resolution nested inside an effect (a trigger resolved by an effect,
/// a copy) sees its own source and the outer one comes back afterwards. The
/// value is <see cref="AsyncLocal{T}"/>: it follows the resolution across
/// awaits, and a simulation clone resolving on its own flow sees only its own.
/// </summary>
public static class DamageSourceScope
{
    private static readonly AsyncLocal<object?> Resolving = new();

    /// <summary>The stack object resolving on this flow, or null.</summary>
    public static object? Current => Resolving.Value;

    /// <summary>Make <paramref name="stackObject"/> the resolving object until
    /// the returned handle is disposed; disposing restores the previous one.</summary>
    public static IDisposable Enter(object? stackObject)
    {
        var previous = Resolving.Value;
        Resolving.Value = stackObject;
        return new Restore(previous);
    }

    /// <summary>
    /// CR 120.1 / 609.7 — the source object of a stack object's damage: a
    /// spell's card, or an ability's source. Its object reference identifies
    /// the right incarnation for last-known information (CR 400.7, 608.2h).
    /// </summary>
    public static object? SourceOf(object? stackObject) => stackObject switch
    {
        null => null,
        Spells.ISpell spell => spell.Card,
        Abilities.IActivatedAbility activated => activated.Source,
        Abilities.ITriggeredAbility triggered => triggered.Source,
        _ => stackObject,
    };

    /// <summary>CR 400.7 — the object that source is for the stack object: the one it named as
    /// it was cast, activated or triggered. Null where it named none.</summary>
    internal static ObjectRef? ObjectOf(object? stackObject) => stackObject switch
    {
        Spells.Spell spell => spell.SourceObject,
        Abilities.ActivatedAbility activated => activated.SourceObject,
        Abilities.TriggeredAbility triggered => triggered.SourceObject,
        _ => null,
    };

    private sealed class Restore(object? previous) : IDisposable
    {
        private bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            Resolving.Value = previous;
        }
    }
}

/// <summary>
/// #3991 — what the rules read from a damage source, in one place: lifelink
/// (CR 702.15b), deathtouch (702.2b), infect (702.90b-c) and wither
/// (702.80a) apply to any damage the source deals, combat or not, and toxic
/// (702.164c) to its combat damage. All are read from the source as it is (or
/// last existed) when the damage is dealt.
/// </summary>
public sealed record DamageSourceInfo(
    object Source,
    Player? Controller,
    bool Lifelink,
    bool Deathtouch,
    bool MinusCountersToCreatures,
    bool PoisonToPlayers,
    int Toxic)
{
    /// <summary>The exact object named by the instruction or remembered for the departed resolving source (CR 400.7).</summary>
    internal ObjectRef? Object { get; init; }
    internal ObjectSnapshot? LastKnown { get; init; }

    /// <summary>
    /// CR 707.10, 109.5 — a resolving spell copy has its own controller even though it shares the card.
    /// An ability names the object that was its source. If that object left, use its controller as it left,
    /// even if the same card has returned under another player's control (CR 113.7a, 608.2h).
    /// </summary>
    internal static Player? ControllerOf(object? source)
    {
        var resolving = DamageSourceScope.Current;
        return ControllerOf(source, resolving, Departed(source, resolving));
    }

    private static Player? ControllerOf(object? source, object? resolving, ObjectSnapshot? departed)
    {
        if (resolving is Spells.ISpell spell && ReferenceEquals(spell.Card, source)) return spell.Controller;
        if (departed is not null) return departed.Controller ?? (source as Card)?.Owner;
        return (source as ICard)?.Controller ?? (source as ICard)?.Owner ?? (source as Emblem)?.Controller ?? source as Player;
    }

    private static ObjectSnapshot? Departed(object? source, object? resolving) =>
        source is Card card && DamageSourceScope.ObjectOf(resolving) is { } named
        && named.CardId == card.Ref.CardId ? ObjectViews.LastSeen(card, named) : null;

    public static DamageSourceInfo Of(object source)
    {
        var resolving = DamageSourceScope.Current;
        var departed = Departed(source, resolving);
        return From(source, ControllerOf(source, resolving, departed),
            departed?.DamageKeywords ?? DamageKeywords.Of(source as Card), departed?.Ref, departed);
    }

    /// <summary>CR 608.2h. An instruction naming the triggering permanent reads that object,
    /// even if its card has returned as a different object. It does not read the stack bearer.</summary>
    internal static DamageSourceInfo? Of(Card card, ObjectRef named)
    {
        if (card is Permanent { IsPresentOnBattlefield: true, HasLeftTheGame: false } permanent && permanent.Ref == named)
            return Current(permanent);
        if (ObjectViews.LastSeen(card, named) is { Zone: ZoneType.Battlefield } departed)
            return From(card, departed.Controller, departed.DamageKeywords, named, departed);
        // Turning a manifested object face up can give the same object another card representation (CR 708.8).
        return card.Owner?.Game?.TryGet(named) is Permanent { IsPresentOnBattlefield: true } revealed ? Current(revealed) : null;

        DamageSourceInfo Current(Permanent permanent) =>
            From(permanent, permanent.Controller, DamageKeywords.Of(permanent), named);
    }

    private static DamageSourceInfo From(object source, Player? controller, DamageKeywords keywords,
        ObjectRef? named = null, ObjectSnapshot? departed = null) =>
        new DamageSourceInfo(
            source,
            controller,
            keywords.Lifelink,
            keywords.Deathtouch,
            keywords.Wither || keywords.Infect,
            keywords.Infect,
            keywords.Toxic) { Object = named, LastKnown = departed };
}

/// <summary>
/// The effective keywords the damage funnel needs from a current or departed object
/// (CR 608.2h, 120.3, #5301).
/// </summary>
internal readonly record struct DamageKeywords(bool Lifelink, bool Deathtouch, bool Wither, bool Infect, int Toxic)
{
    internal static DamageKeywords Of(Card? card) => card switch
    {
        Permanent permanent => new(
            CombatAbilities.HasLifelink(permanent),
            CombatAbilities.HasDeathtouch(permanent),
            CombatAbilities.HasWither(permanent),
            CombatAbilities.HasInfect(permanent),
            CombatAbilities.HasKeyword(permanent, "Toxic") ? CombatAbilities.GetToxic(permanent) : 0),
        // CR 702.15b: a spell can have lifelink as its damage is dealt.
        { Zone: ZoneType.Stack } => new(SpellHasLifelink(card), false, false, false, 0),
        _ => default,
    };

    private static bool SpellHasLifelink(Card card)
    {
        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is Abilities.KeywordAbility keyword
                && string.Equals(keyword.Keyword, "Lifelink", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
