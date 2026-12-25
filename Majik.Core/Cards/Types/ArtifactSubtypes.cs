using System.Collections.Immutable;

namespace Majik.Core.Cards.Types;

/// <summary>CR 205.3g. The artifact types represented by <see cref="CardSubtype"/>.</summary>
internal static class ArtifactSubtypes
{
    internal static ImmutableHashSet<CardSubtype> All { get; } =
    [
        CardSubtype.Attraction, CardSubtype.Blood, CardSubtype.Bobblehead, CardSubtype.Book, CardSubtype.Clue,
        CardSubtype.Communicator, CardSubtype.Contraption, CardSubtype.Equipment, CardSubtype.Food,
        CardSubtype.Fortification, CardSubtype.Gold, CardSubtype.Heartwood, CardSubtype.Incubator,
        CardSubtype.Infinity, CardSubtype.Junk, CardSubtype.Lander,
        CardSubtype.Map, CardSubtype.Mutagen, CardSubtype.Powerstone, CardSubtype.Spacecraft, CardSubtype.Stone,
        CardSubtype.Treasure, CardSubtype.Vehicle, CardSubtype.Vibranium,
    ];
}
