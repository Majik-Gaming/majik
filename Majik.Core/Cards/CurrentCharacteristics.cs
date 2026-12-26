using System.Collections.Immutable;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>Mana value and colours of the object in its current zone (CR 105.2, 202.3, 613.1a/e, 707.2).
/// Use the object reference for a battlefield object an effect still refers to after it leaves (CR 608.2h).</summary>
internal static class CurrentCharacteristics
{
    public static int ManaValue(ICard card) => card switch
    {
        Permanent { Zone: ZoneType.Battlefield } permanent => permanent.GetEffectiveManaValue(),
        Card { Zone: ZoneType.Stack } concrete when (concrete.Controller ?? concrete.Owner)?.Game is { } game =>
            SpellManaValue.CurrentOf(concrete, game.Services.Stack),
        _ => SpellManaValue.Of(card),
    };

    public static IReadOnlySet<ManaColor> Colors(ICard card) =>
        card is Permanent { Zone: ZoneType.Battlefield } permanent
            ? permanent.GetEffectiveColors()
            : CardColors.GetColors(card);

    public static int ManaValue(Card card, ObjectRef reference) => TrackedObject.StillNames(card, reference)
        ? ManaValue(card)
        : card.Memory?.Of(reference)?.DamageCharacteristics?.ManaValue ?? 0;

    public static IReadOnlySet<ManaColor> Colors(Card card, ObjectRef reference) => TrackedObject.StillNames(card, reference)
        ? Colors(card)
        : card.Memory?.Of(reference)?.DamageCharacteristics?.Colors ?? ImmutableHashSet<ManaColor>.Empty;
}
