using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.Cards;

/// <summary>CR 700.6: one quality suffices, using the type line appropriate to the zone or layer.</summary>
internal static class HistoricCharacteristics
{
    internal static bool Matches(ICard card) =>
        Matches(card, CurrentCharacteristics.HasType, CurrentCharacteristics.HasSupertype, CurrentCharacteristics.HasSubtype);

    internal static bool Matches(ObjectCharacteristics now) =>
        Matches(now, static (value, type) => value.Types.Contains(type),
            static (value, type) => value.Supertypes.Contains(type),
            static (value, type) => value.Subtypes.Contains(type));

    internal static bool BeforeTypeLayer(Card card) =>
        Matches(card, ContinuousEffectsService.SeedHasType, ContinuousEffectsService.SeedHasSupertype,
            ContinuousEffectsService.SeedHasSubtype);

    private static bool Matches<T>(T characteristics, Func<T, CardType, bool> hasType,
        Func<T, CardSupertype, bool> hasSupertype, Func<T, CardSubtype, bool> hasSubtype) =>
        hasType(characteristics, CardType.Artifact)
        || hasSupertype(characteristics, CardSupertype.Legendary)
        || hasSubtype(characteristics, CardSubtype.Saga);
}
