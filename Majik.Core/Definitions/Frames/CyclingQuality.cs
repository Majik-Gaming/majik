using Majik.Core.Cards;
using Majik.Core.Cards.Types;

namespace Majik.Core.Definitions;

/// <summary>One term of a typecycling search quality (CR 702.29e). All printed terms must match.</summary>
public abstract record CyclingQuality
{
    private protected CyclingQuality() { }

    internal abstract bool Matches(ICard card);
    internal abstract string Word { get; }

    public sealed record Supertype(CardSupertype Value) : CyclingQuality
    {
        internal override bool Matches(ICard card) => CurrentCharacteristics.HasSupertype(card, Value);
        internal override string Word => Value.ToString().ToLowerInvariant();
    }

    public sealed record Type(CardType Value) : CyclingQuality
    {
        internal override bool Matches(ICard card) => CurrentCharacteristics.HasType(card, Value);
        internal override string Word => Value.ToString().ToLowerInvariant();
    }

    public sealed record Subtype(CardSubtype Value) : CyclingQuality
    {
        internal override bool Matches(ICard card) => CurrentCharacteristics.HasSubtype(card, Value);
        internal override string Word => Value.ToString();
    }

    internal const string Suffix = "cycling";

    internal static string KeywordOf(Seq<CyclingQuality> quality)
    {
        var text = string.Join(' ', quality.Select(term => term.Word));
        return char.ToUpperInvariant(text[0]) + text[1..].ToLowerInvariant() + Suffix;
    }

    internal static string KindOf(Seq<CyclingQuality> quality) =>
        string.Join(' ', quality.Select(term => term.Word)) + " card";

    internal static bool Matches(Seq<CyclingQuality> quality, ICard card)
    {
        for (var i = 0; i < quality.Count; i++)
            if (!quality[i].Matches(card)) return false;
        return true;
    }

    internal static Seq<CyclingQuality> ReadKeyword(string name)
    {
        if (name.Length <= Suffix.Length || !name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
            return default;
        var terms = new List<CyclingQuality>();
        foreach (var word in name[..^Suffix.Length].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!word.All(char.IsLetter)) return default;
            if (Enum.TryParse<CardSupertype>(word, ignoreCase: true, out var supertype)) terms.Add(new Supertype(supertype));
            else if (Enum.TryParse<CardType>(word, ignoreCase: true, out var type)) terms.Add(new Type(type));
            else if (Enum.TryParse<CardSubtype>(word, ignoreCase: true, out var subtype)) terms.Add(new Subtype(subtype));
            else return default;
        }
        return new Seq<CyclingQuality>(terms);
    }
}
