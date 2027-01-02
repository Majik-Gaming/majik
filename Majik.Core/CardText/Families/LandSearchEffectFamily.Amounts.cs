using System.Globalization;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class LandSearchEffectFamily
{
    private const string AndOr = " cards and/or ";
    private static readonly ObjectFilter BasicLand = LandQuality.Of(basic: true, []);

    private static int? Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        ? value : null;

    private static string I(int value) => DefinitionLiterals.Number(value);

    private static int ReadCount(string words) => words == "ten" ? 10 : LineText.NumberOf(words);

    private static string? PluralAmount(EffectDef.SearchForLands node)
    {
        if (node.Count == EffectDef.SearchForLands.Unbounded) return node.UpTo ? "any number of" : null;
        var number = node.Amount is QuantityDef.X ? "X" : node.Count == 10 ? "ten" : LineText.NumberWord(node.Count);
        return number is null ? null : (node.UpTo ? "up to " : "") + number;
    }

    private static (ObjectFilter Filter, int Lower, int Upper)? Range(ObjectFilter filter) =>
        filter is ObjectFilter.And(var kind, ObjectFilter.And(ObjectFilter.CardManaValue upper,
            ObjectFilter.Not(ObjectFilter.CardManaValue below)))
            && below.AtMost >= -1 && upper.AtMost - below.AtMost == 2
            ? (kind, below.AtMost + 1, upper.AtMost) : null;

    private static ObjectFilter? ReadAndOr(bool basic, string quality)
    {
        var at = quality.IndexOf(AndOr, StringComparison.Ordinal);
        if (!basic || !quality.AsSpan(0, at).SequenceEqual("land")) return null;
        var other = quality[(at + AndOr.Length)..];
        return LibrarySearchQuality.Read(other) is ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Gate or CardSubtype.Desert } subtype
            ? BasicLand | subtype : null;
    }

    private static string? AndOrWords(ObjectFilter filter) =>
        filter is ObjectFilter.Or(var land, ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Gate or CardSubtype.Desert } other)
            && land == BasicLand ? $"basic land cards and/or {other.Subtype} cards" : null;

    private static bool CanFindTwoBasics(ObjectFilter filter) => filter == BasicLand || AndOrWords(filter) is not null;

    private static string? PrintTopSeveral(EffectDef.SearchForLands node)
    {
        if (node is not { ShareALandType: false, UntapFoundIf: null, ConditionalShuffle: false,
            GraveyardFirst: false, ThenPutInHand: false, Reveal: null, ManaValue: null, Amount: null,
            Searchers: LibrarySearchers.You, TheCardOnTop: false }
            || Sought(node) is not { } quality || PluralAmount(node) is not { } amount) return null;
        var reveal = node.SaysCard ? "those cards" : "them";
        var put = node.TopInAnyOrder ? "those cards on top in any order" : "them on top";
        return $"search your library for {amount} {quality}s, reveal {reveal}, then shuffle and put {put}";
    }
}
