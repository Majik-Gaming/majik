using System.Collections.Immutable;
using Majik.Core.Cards.Types;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// Zone-aware type line, mana value and colour reads (CR 105.2, 202.3, 613.1, 707.2).
/// Type queries on the battlefield stop at layer 4. Use the object reference
/// when an effect still refers to the permanent that left (CR 608.2h).
/// </summary>
public static class CurrentCharacteristics
{
    public static int ManaValue(ICard card) => card switch
    {
        Permanent { IsPresentOnBattlefield: true } permanent => permanent.GetEffectiveManaValue(),
        Card { Zone: ZoneType.Stack } concrete when (concrete.Controller ?? concrete.Owner)?.Game is { } game =>
            SpellManaValue.CurrentOf(concrete, game.Services.Stack),
        _ => SpellManaValue.Of(card),
    };

    /// <summary>CR 700.9: a counter, any Equipment, or an Aura controlled by the creature's controller.</summary>
    internal static bool IsModified(Permanent permanent) =>
        permanent.Counters.HasAny || permanent.Attachments.Any(attachment => attachment.IsPresentOnBattlefield
            && Modifies(HasSubtype(attachment, CardSubtype.Equipment),
                ReferenceEquals(attachment.Controller, permanent.Controller), HasSubtype(attachment, CardSubtype.Aura)));

    internal static bool Modifies(bool equipment, bool sameController, bool aura) =>
        equipment || sameController && aura;

    // CR 701.27h: the face showing matters, including when the back face entered directly.
    internal static bool IsTransformed(Permanent permanent) =>
        permanent is { IsPresentOnBattlefield: true, IsFaceDown: false }
        && (permanent.MdfcState is { IsBackFace: true }
            || permanent.PrintedDefinition is { Layout: Definitions.Layout.Transform or Definitions.Layout.ModalDfc }
                && permanent.CastFace?.Selection == Definitions.FaceSelection.Back);

    public static IReadOnlySet<ManaColor> Colors(ICard card) => (card as Card)?.ProjectedColors ?? (card switch
    {
        Permanent { IsPresentOnBattlefield: true } permanent => permanent.GetEffectiveColors(),
        { Zone: ZoneType.Stack } when (card.Controller ?? card.Owner)?.Game?.Services.Stack.ColorChangedSpellOf(card) is { } spell =>
            Colors(spell),
        _ => CardColors.GetColors(card),
    });

    /// <summary>The colors of this stack occurrence, including a change that affects a spell copy alone (CR 707.2).</summary>
    public static IReadOnlySet<ManaColor> Colors(Spells.ISpell spell) =>
        spell is Spells.Spell { ColorState: { } state } ? state.Colors : CardColors.GetColors(spell.Card);

    public static int ManaValue(Card card, ObjectRef reference) => ManaValue(card, reference, 0);

    internal static int ManaValue(Card card, ObjectRef reference, int lastKnown) =>
        TrackedObject.StillNames(card, reference) && card is not Permanent { IsPhasedOut: true }
            ? ManaValue(card)
            : ObjectViews.LastSeen(card, reference)?.DamageCharacteristics?.ManaValue ?? lastKnown;

    public static IReadOnlySet<ManaColor> Colors(Card card, ObjectRef reference) => TrackedObject.StillNames(card, reference) && card is not Permanent { IsPhasedOut: true }
        ? Colors(card)
        : ObjectViews.LastSeen(card, reference)?.DamageCharacteristics?.Colors ?? ImmutableHashSet<ManaColor>.Empty;

    /// <summary>CR 205.1b / 613.1d — <paramref name="o"/> is a permanent on the
    /// battlefield whose current card types include Creature.</summary>
    public static bool IsCreatureOnBattlefield(object? o) =>
        o is Permanent { IsPresentOnBattlefield: true } p && HasType(p, CardType.Creature);

    /// <summary>CR 205.1b / 613.1d — <paramref name="o"/> is a permanent whose
    /// current card types include Creature, wherever it is (a resolution
    /// re-check pairs this with its own zone test).</summary>
    public static bool IsCreature(object? o) =>
        o is Permanent p && HasType(p, CardType.Creature);

    /// <summary>CR 205.1b / 613.1d — <paramref name="o"/> is a permanent on the
    /// battlefield whose current card types include Planeswalker.</summary>
    public static bool IsPlaneswalkerOnBattlefield(object? o) =>
        o is Permanent { IsPresentOnBattlefield: true } p && HasType(p, CardType.Planeswalker);

    /// <summary>CR 205.1b / 613.1d / 604.3 — <paramref name="card"/> has
    /// <paramref name="type"/> right now: the layer-computed types for a
    /// permanent on the battlefield, otherwise the card's own (a cast face or an
    /// off-battlefield ability included). The read to use instead of
    /// <c>card.HasType</c> (#4467). Off the battlefield no layer-4 effect is
    /// applied: none is implemented today. One that changes types of cards in
    /// other zones (CR 611.3, e.g. Conspiracy) belongs here, so every caller
    /// gets it.</summary>
    public static bool HasType(ICard card, CardType type) =>
        card is Permanent { IsPresentOnBattlefield: true, ActiveEffects: { } effects } p
            ? effects.EffectiveTypes(p).Contains(type)
            : card.HasType(type);

    /// <summary>CR 110.4a. A permanent card or spell has at least one of these types.</summary>
    internal static ReadOnlySpan<CardType> PermanentCardTypes =>
        [CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Land, CardType.Planeswalker];

    /// <summary>CR 110.4a. A permanent card or spell has a permanent type.</summary>
    public static bool IsPermanentCard(ICard card)
    {
        foreach (var type in PermanentCardTypes)
            if (HasType(card, type)) return true;
        return false;
    }

    /// <summary><see cref="IsPermanentCard"/> for "nonland permanent card".</summary>
    public static bool IsNonlandPermanentCard(ICard card) => IsPermanentCard(card) && !HasType(card, CardType.Land);

    /// <summary>CR 205.1b / 613.1d — the subtype counterpart of
    /// <see cref="HasType"/>.</summary>
    public static bool HasSubtype(ICard card, CardSubtype subtype) =>
        card is Permanent { IsPresentOnBattlefield: true, ActiveEffects: { } effects } p
            ? effects.EffectiveSubtypes(p).Contains(subtype)
            : card.HasSubtype(subtype);

    /// <summary>CR 205.4 / 613.1d — the supertype counterpart of <see cref="HasType"/>.</summary>
    public static bool HasSupertype(ICard card, CardSupertype supertype) =>
        card is Permanent { IsPresentOnBattlefield: true, ActiveEffects: { } effects } p
            ? effects.ContainsSupertype(p, supertype)
            : card.HasSupertype(supertype);

    /// <summary>CR 205.1b / 613.1d / 604.3 — every card type
    /// <paramref name="card"/> has right now; the list behind
    /// <see cref="HasType"/>, for a caller that compares whole type lines (a
    /// protection quality, a move's last-known information).</summary>
    public static IReadOnlyCollection<CardType> Types(ICard card) =>
        card is Permanent { IsPresentOnBattlefield: true, ActiveEffects: { } effects } p
            ? effects.EffectiveTypes(p)
            : card.CardTypes;

    /// <summary>CR 205.1b / 613.1d — the subtype counterpart of
    /// <see cref="Types"/>.</summary>
    public static IReadOnlyCollection<CardSubtype> Subtypes(ICard card) =>
        card is Permanent { IsPresentOnBattlefield: true, ActiveEffects: { } effects } p
            ? effects.EffectiveSubtypes(p)
            : card.Subtypes;

    /// <summary>The permanents among <paramref name="cards"/> that are creatures
    /// right now (CR 205.1b, 613.1d). Use in place of
    /// <c>OfType&lt;Creature&gt;()</c> in a target candidate pool.</summary>
    public static IEnumerable<Permanent> Creatures(this IEnumerable<ICard> cards) =>
        cards.OfType<Permanent>().Where(static p => HasType(p, CardType.Creature));

    /// <summary><see cref="Creatures(IEnumerable{ICard})"/> over objects.</summary>
    public static IEnumerable<Permanent> Creatures(this IEnumerable<object> objects) =>
        objects.OfType<Permanent>().Where(static p => HasType(p, CardType.Creature));
}
