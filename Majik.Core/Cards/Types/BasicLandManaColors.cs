using System.Collections.Frozen;
using System.Collections.Immutable;

namespace Majik.Core.Cards.Types;

/// <summary>CR 205.3i, 305.6. The five basic land types in mana order, and their intrinsic mana.
/// Being basic is a separate supertype. Wastes has only its printed mana ability.</summary>
public static class BasicLandManaColors
{
    private static readonly ImmutableArray<(CardSubtype Type, string Symbol)> Basics =
    [
        (CardSubtype.Plains, "W"), (CardSubtype.Island, "U"), (CardSubtype.Swamp, "B"),
        (CardSubtype.Mountain, "R"), (CardSubtype.Forest, "G"),
    ];

    internal static ImmutableArray<CardSubtype> Types { get; } = [.. Basics.Select(pair => pair.Type)];

    public static IReadOnlyDictionary<CardSubtype, string> Map { get; } =
        Basics.ToFrozenDictionary(pair => pair.Type, pair => pair.Symbol);

    public static bool IsBasicLandSubtype(CardSubtype subtype) => Map.ContainsKey(subtype);

    internal static uint Bit(CardSubtype type) => Types.IndexOf(type) is var index and >= 0 ? 1u << index : 0;
}
