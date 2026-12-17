using System.Collections.Frozen;
using System.Collections.Immutable;
using Majik.Core.Cards.Types;

namespace Majik.Core.Abilities;

/// <summary>CR 702.14. A concrete landwalk marker and the current characteristics one land must have.</summary>
internal sealed record Landwalk(string Marker, uint Bit, ImmutableArray<CardSubtype> Subtypes)
{
    public ImmutableArray<CardType> RequiredTypes { get; init; } = [];
    public ImmutableArray<CardType> ExcludedTypes { get; init; } = [];
    public ImmutableArray<CardSupertype> RequiredSupertypes { get; init; } = [];
    public ImmutableArray<CardSupertype> ExcludedSupertypes { get; init; } = [];

    internal static ImmutableArray<Landwalk> All { get; } =
    [
        new("Plainswalk", 1u << 0, [CardSubtype.Plains]),
        new("Islandwalk", 1u << 1, [CardSubtype.Island]),
        new("Swampwalk", 1u << 2, [CardSubtype.Swamp]),
        new("Mountainwalk", 1u << 3, [CardSubtype.Mountain]),
        new("Forestwalk", 1u << 4, [CardSubtype.Forest]),
        new("Desertwalk", 1u << 5, [CardSubtype.Desert]),
    ];

    private static readonly FrozenDictionary<string, Landwalk> ByMarker =
        All.ToFrozenDictionary(walk => walk.Marker, StringComparer.OrdinalIgnoreCase);

    public static Landwalk? Find(string marker) => ByMarker.GetValueOrDefault(marker);

    internal static uint Matching(IReadOnlyCollection<CardType> types, IReadOnlyCollection<CardSubtype> subtypes,
        IReadOnlyCollection<CardSupertype> supertypes, uint alreadyMatched)
    {
        if (!types.Contains(CardType.Land)) return alreadyMatched;
        foreach (var walk in All)
            if ((alreadyMatched & walk.Bit) == 0 && walk.Matches(types, subtypes, supertypes))
                alreadyMatched |= walk.Bit;
        return alreadyMatched;
    }

    private bool Matches(IReadOnlyCollection<CardType> types, IReadOnlyCollection<CardSubtype> subtypes,
        IReadOnlyCollection<CardSupertype> supertypes)
    {
        foreach (var subtype in Subtypes)
            if (!subtypes.Contains(subtype)) return false;
        foreach (var type in RequiredTypes)
            if (!types.Contains(type)) return false;
        foreach (var type in ExcludedTypes)
            if (types.Contains(type)) return false;
        foreach (var supertype in RequiredSupertypes)
            if (!supertypes.Contains(supertype)) return false;
        foreach (var supertype in ExcludedSupertypes)
            if (supertypes.Contains(supertype)) return false;
        return true;
    }
}
