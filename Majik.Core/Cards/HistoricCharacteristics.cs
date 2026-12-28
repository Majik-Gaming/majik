using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.Cards;

/// <summary>CR 700.6: an artifact, a legendary object or a Saga is historic. One quality suffices, using the type line
/// appropriate to the zone or layer. A static grant reads its group's type line after layer 4 and gives its keywords in layer 6
/// (CR 611.3a, 613.1d, 613.1f), so an object with two of the qualities gets one grant from each ability.</summary>
internal static class HistoricCharacteristics
{
    internal static bool Matches(ICard card) =>
        Matches(card, CurrentCharacteristics.HasType, CurrentCharacteristics.HasSupertype, CurrentCharacteristics.HasSubtype);

    internal static bool Matches(ObjectCharacteristics now) =>
        Matches(now, static (value, type) => value.Types.Contains(type),
            static (value, type) => value.Supertypes.Contains(type),
            static (value, type) => value.Subtypes.Contains(type));

    /// <summary>What a permanent that has left was as it left (CR 608.2h).</summary>
    internal static bool Matches(DamageSourceCharacteristics was) =>
        Matches(was, static (value, type) => value.Types.Contains(type),
            static (value, type) => value.Supertypes.Contains(type),
            static (value, type) => value.Subtypes.Contains(type));

    internal static bool BeforeTypeLayer(Card card) =>
        Matches(card, ContinuousEffectsService.SeedHasType, ContinuousEffectsService.SeedHasSupertype,
            ContinuousEffectsService.SeedHasSubtype);

    internal static bool AtDeclaration(Card card) =>
        Matches(card, CurrentCharacteristics.HasType, LiveRead.HasSettledSupertype, CurrentCharacteristics.HasSubtype);

    internal static bool AsItEnters(ZoneMoveIntent entry) =>
        Matches(entry, static (value, type) => value.EntersWithType(type),
            static (value, type) => value.EntersWithSupertype(type),
            static (value, type) => value.EntersWithSubtype(type));

    private static bool Matches<T>(T characteristics, Func<T, CardType, bool> hasType,
        Func<T, CardSupertype, bool> hasSupertype, Func<T, CardSubtype, bool> hasSubtype) =>
        hasType(characteristics, CardType.Artifact)
        || hasSupertype(characteristics, CardSupertype.Legendary)
        || hasSubtype(characteristics, CardSubtype.Saga);
}
