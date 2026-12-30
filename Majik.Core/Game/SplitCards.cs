using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.ValueObjects;

namespace Majik.Core.Game;

/// <summary>One half of a split card (CR 709.1): its name, mana cost and
/// whether it is a sorcery (else an instant).</summary>
public sealed record SplitHalfSpec(string Name, string ManaCost, bool IsSorcery)
{
    public ManaCost Cost => ValueObjects.ManaCost.Parse(ManaCost);

    public Cards.Types.CardType Type => IsSorcery ? Cards.Types.CardType.Sorcery : Cards.Types.CardType.Instant;

    /// <summary>CR 709.3a — this half as a spell on the stack: its own name,
    /// mana cost and type only.</summary>
    public SpellFace Face => SpellFace.Spell(Name, Cost, Type);
}

/// <summary>A split card (CR 709): its two halves, and whether it has fuse
/// (CR 702.102).</summary>
public sealed record SplitCardSpec(string Name, SplitHalfSpec Left, SplitHalfSpec Right, bool Fuse)
{
    public bool Aftermath { get; init; }

    /// <summary>Whether <paramref name="card"/> is this split card (by its
    /// combined name or, when built as its left half, that half's name). The
    /// printed name is read, so a half being cast still counts.</summary>
    public bool Is(ICard card) => card is not null
        && (string.Equals(SplitCards.PrintedName(card), Name, StringComparison.Ordinal)
            || string.Equals(SplitCards.PrintedName(card), Left.Name, StringComparison.Ordinal));

    public SplitHalfSpec this[SplitCardCast.Half half] => half == SplitCardCast.Half.Left ? Left : Right;

    /// <summary>CR 702.102c — a fused split spell's mana cost is the total of
    /// both halves' mana costs.</summary>
    public ManaCost FusedCost => SplitCardCast.FuseCost(Left.ManaCost, Right.ManaCost);

    /// <summary>CR 709.4d / 702.102c — a fused split spell has both halves'
    /// characteristics combined: both names, the total mana cost, both types.</summary>
    public SpellFace RightFace => Right.Face with { Selection = Definitions.FaceSelection.Back };

    public SpellFace FusedFace => new(
        Name, FusedCost,
        Left.Type == Right.Type ? new[] { Left.Type } : new[] { Left.Type, Right.Type },
        Array.Empty<Cards.Types.CardSubtype>(), Definitions.FaceSelection.Both);
}

/// <summary>
/// Rule 709. The embedded spell pairs and their legacy half-definition lookup keys.
/// Rooms use their own door definitions (Rule 709.5).
/// </summary>
public static class SplitCards
{
    private static readonly Lazy<FrozenDictionary<string, SplitCardSpec>> Index =
        new(() => BuildIndex(EmbeddedCardRepository.SharedRows));

    /// <summary>Every split spell pair in the embedded card pool.</summary>
    public static IEnumerable<SplitCardSpec> All =>
        Index.Value.Where(entry => entry.Key == entry.Value.Name).Select(entry => entry.Value);

    internal const string FuseKeyword = "Fuse";

    internal static bool IsOrdinarySpellPair(CardEntity row) =>
        IsSpellPair(row) && !row.ScryfallKeywords.Contains(FuseKeyword);

    // Rule 702.102a. Scryfall repeats the card-wide keyword on both faces.
    internal static bool IsFuseSpellPair(CardEntity row) =>
        IsSpellPair(row) && row.ScryfallKeywords.Contains(FuseKeyword)
        && FuseMarkerCount(row.Faces[0]) == 1 && FuseMarkerCount(row.Faces[1]) == 1;

    internal static bool CanGenerateSpellPair(CardEntity row) =>
        IsSpellPair(row) && (row.ScryfallKeywords.Contains(FuseKeyword)
            ? IsFuseSpellPair(row) : FuseMarkerCount(row.Faces[0]) == 0 && FuseMarkerCount(row.Faces[1]) == 0);

    internal static bool IsFuseMarker(string text) => text == FuseKeyword;

    private static int FuseMarkerCount(CardEntityFace face) =>
        face.OracleText?.Split('\n').Count(line => LineSplitter.WithoutReminderText(line) == FuseKeyword) ?? 0;

    private static bool IsSpellPair(CardEntity row) =>
        row is { Layout: "split", Faces: [var left, var right] }
        && left.TypeLine is "Instant" or "Sorcery" && right.TypeLine is "Instant" or "Sorcery"
        && !string.IsNullOrEmpty(left.ManaCost) && !string.IsNullOrEmpty(right.ManaCost)
        && !string.IsNullOrWhiteSpace(left.OracleText) && !string.IsNullOrWhiteSpace(right.OracleText)
        && left.Name != right.Name && row.Name == $"{left.Name} // {right.Name}"
        && !row.ScryfallKeywords.Contains("Aftermath");

    internal static FrozenDictionary<string, SplitCardSpec> BuildIndex(IEnumerable<CardEntity> rows)
    {
        var entries = new Dictionary<string, SplitCardSpec>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.Layout != "split" || row.Faces is not [var left, var right]) continue;
            if (ReadHalf(left) is not { } first || ReadHalf(right) is not { } second) continue;

            var spec = new SplitCardSpec(row.Name, first, second, row.ScryfallKeywords.Contains("Fuse"))
            {
                Aftermath = row.ScryfallKeywords.Contains("Aftermath"),
            };
            Add(spec.Name, spec);
            Add(first.Name, spec);
        }
        return entries.ToFrozenDictionary(StringComparer.Ordinal);

        void Add(string name, SplitCardSpec spec)
        {
            if (!entries.TryAdd(name, spec))
                throw new InvalidOperationException(
                    $"Ambiguous split card name '{name}' on '{entries[name].Name}' and '{spec.Name}'.");
        }
    }

    private static SplitHalfSpec? ReadHalf(CardEntityFace face) => face.TypeLine switch
    {
        "Instant" => new(face.Name, face.ManaCost ?? "", IsSorcery: false),
        "Sorcery" => new(face.Name, face.ManaCost ?? "", IsSorcery: true),
        _ => null,
    };

    /// <summary>The split spell pair this object represents, if any. The printed definition
    /// identifies deck cards even when a legacy factory builds them under the left name.</summary>
    public static SplitCardSpec? For(ICard card)
    {
        if (card is Card { SplitSpec: { } stamped }) return stamped;
        if (card is Card { PrintedDefinition: { } print })
            return print.Layout == Definitions.Layout.Split ? Named(print.Name) : null;
        // A legacy stand-in is a half's definition key, never a physical split card.
        if (card is null || TryGetHalf(card, out _, out _)) return null;
        return Index.Value.GetValueOrDefault(PrintedName(card));
    }

    /// <summary>The name <paramref name="card"/> was built with, not the face
    /// it may be being cast as (<see cref="Card.PrintedName"/>).</summary>
    public static string PrintedName(ICard card) => card is Card c ? c.PrintedName : card.Name;

    /// <summary>The split card named <paramref name="name"/>, or null.</summary>
    public static SplitCardSpec? Named(string name) =>
        !string.IsNullOrEmpty(name) && Index.Value.GetValueOrDefault(name) is { } spec && spec.Name == name ? spec : null;

    private sealed record HalfOf(ICard Whole, SplitCardCast.Half Half);

    private static readonly ConditionalWeakTable<ICard, HalfOf> Halves = new();
    private static readonly ConditionalWeakTable<ICard, ICard[]> References = new();

    /// <summary>
    /// The stand-in for <paramref name="half"/> of <paramref name="whole"/>:
    /// the key under which that half's definition is resolved. One object per
    /// card and half, so a memoized lookup is reused.
    /// </summary>
    public static ICard HalfReference(ICard whole, SplitCardCast.Half half)
    {
        ArgumentNullException.ThrowIfNull(whole);
        var spec = For(whole) ?? throw new ArgumentException($"{whole.Name} is not a split card", nameof(whole));
        var pair = References.GetValue(whole, w => new[] { Build(w, spec, SplitCardCast.Half.Left), Build(w, spec, SplitCardCast.Half.Right) });
        return pair[(int)half];
    }

    private static ICard Build(ICard whole, SplitCardSpec spec, SplitCardCast.Half half)
    {
        var h = spec[half];
        Card card = h.IsSorcery ? new Sorcery(h.Name, h.ManaCost) : new Instant(h.Name, h.ManaCost);
        if (whole.Owner is { } owner) card.SetOwner(owner);
        Halves.Add(card, new HalfOf(whole, half));
        return card;
    }

    /// <summary>When <paramref name="reference"/> is a <see cref="HalfReference"/>:
    /// the card it stands for and which half.</summary>
    public static bool TryGetHalf(ICard reference, out ICard whole, out SplitCardCast.Half half)
    {
        if (reference is not null && Halves.TryGetValue(reference, out var of))
        {
            whole = of.Whole;
            half = of.Half;
            return true;
        }
        whole = null!;
        half = default;
        return false;
    }
}
