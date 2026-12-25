using System.Collections.Frozen;

namespace Majik.Core.Cards.Types;

/// <summary>CR 205.3i, 305.7. Setting a basic land type replaces only these subtypes.</summary>
public static class LandSubtypes
{
    public static IReadOnlySet<CardSubtype> All { get; } = BasicLandManaColors.Types.Concat(
    [
        CardSubtype.Cave, CardSubtype.Desert, CardSubtype.Gate, CardSubtype.Lair, CardSubtype.Locus,
        CardSubtype.Mine, CardSubtype.Planet, CardSubtype.PowerPlant, CardSubtype.Sphere,
        CardSubtype.Tower, CardSubtype.Town, CardSubtype.Urzas,
    ]).ToFrozenSet();

    internal static readonly Predicate<CardSubtype> IsLandType = All.Contains;
}
