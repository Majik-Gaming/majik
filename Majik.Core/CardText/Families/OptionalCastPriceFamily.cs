using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>One price reader for buyback, entwine and escalate (CR 702.27a, 702.42a and 702.120a).</summary>
public sealed class OptionalCastPriceFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "optional-cast-price";

    public OptionalCastPriceFamily() : base(FamilyName, "CR 601.2b", "CR 601.2f", "CR 601.2h",
        "CR 702.27a", "CR 702.42a", "CR 702.120a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360740655" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (text is not ['B' or 'E', ..] || card is null
            || !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")) return null;
        var words = LineText.Bare(text);
        return ReadPrice(words) is { } price && Print(price) == words ? new LineReading(Name, words.Replace(',', '^')) : null;
    }

    protected override string? PrintLine(LineReading reading) => PriceOf(reading) is { } price ? Print(price) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PriceOf(reading) is { } price ? Seq.Of<AbilityDef>(price) : null;

    private OptionalCastPriceDef? PriceOf(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null
            ? ReadPrice(reading.Parameters.Replace('^', ','))
            : null;

    private static OptionalCastPriceDef? ReadPrice(string text)
    {
        var at = text.AsSpan().IndexOfAny(' ', '—');
        if (at < 0 || !Enum.TryParse<OptionalPriceKind>(text[..at], out var kind)
            || !Enum.IsDefined(kind)) return null;
        var clause = text[(at + 1)..];
        if (text[at] == ' ')
        {
            if (!clause.StartsWith('{') || !clause.EndsWith('}')) return null;
            try
            {
                var mana = ManaCost.Parse(clause);
                return !mana.HasX && mana.ToBraceString() == clause ? new(kind, Seq.Of<CostDef>(new CostDef.Mana(clause))) : null;
            }
            catch (Exception e) when (e is ArgumentException or FormatException) { return null; }
        }
        if (!clause.EndsWith('.')) return null;
        var parts = clause[..^1].Split(", ", StringSplitOptions.None);
        var costs = new List<CostDef>(parts.Length);
        foreach (var part in parts)
        {
            if (part.Length == 0 || CastCostRows.ReadPart(char.ToLowerInvariant(part[0]) + part[1..]) is not { } cost
                // An optional price does not announce an X (CR 107.3a).
                || cost is CostDef.LifeX)
                return null;
            costs.Add(cost);
        }
        return new(kind, new(costs));
    }

    internal static string Print(OptionalCastPriceDef price) => price.Costs is [CostDef.Mana mana]
        ? $"{price.Kind} {mana.Cost}"
        : $"{price.Kind}—{string.Join(", ", price.Costs.Select(cost => CastCostRows.UpperFirst(CastCostRows.Print(cost)!)))}.";

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not OptionalCastPriceDef price) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var parts = price.Costs.Select(cost => PrintedSacrificeCostFamily.Write(cost, cardName, namespaces)).ToArray();
        return parts.Any(part => part is null) ? null : AbilitySourceCall.Needing(
            $"WithAbility(new OptionalCastPriceDef(OptionalPriceKind.{price.Kind}, Seq.Of<CostDef>({string.Join(", ", parts)})))",
            [.. namespaces]);
    }
}
