using System.Collections.Frozen;
using Majik.Core.Cards.Types;

namespace Majik.Core.CardData;

/// <summary>Printed singular and plural names for the CR 305.6 types in land clauses.</summary>
internal static class BasicLandWords
{
    internal static readonly FrozenDictionary<string, CardSubtype> Singular = Names(plural: false);
    internal static readonly FrozenDictionary<string, CardSubtype> Plural = Names(plural: true);
    internal static readonly string Pattern = string.Join('|', Singular.Keys);
    internal static readonly string PluralPattern = string.Join('|', Plural.Keys);

    internal static string Name(CardSubtype type, bool plural) =>
        plural && type != CardSubtype.Plains ? type + "s" : type.ToString();

    private static FrozenDictionary<string, CardSubtype> Names(bool plural) =>
        BasicLandManaColors.Types.ToFrozenDictionary(
            type => Name(type, plural),
            StringComparer.OrdinalIgnoreCase);
}
