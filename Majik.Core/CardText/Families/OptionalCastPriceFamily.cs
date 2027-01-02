using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>One price reader for buyback, entwine, escalate and bargain (CR 702.27a, 702.42a, 702.120a, 702.166a, 702.194a).</summary>
public sealed class OptionalCastPriceFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "optional-cast-price";

    public OptionalCastPriceFamily() : base(FamilyName, "CR 601.2b", "CR 601.2f", "CR 601.2h",
        "CR 702.27a", "CR 702.42a", "CR 702.120a", "CR 702.166a", "CR 702.194a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360740655" };

    private const string Optional = "As an additional cost to cast this spell, you may ";

    private static readonly OptionalCastPriceDef Bargain = new(OptionalPriceKind.Bargain,
        Seq.Of<CostDef>(CastCostRows.BargainSacrifice));

    internal static bool PrintsBargain(CardEntity card) => Prints(card, OptionalPriceKind.Bargain);

    internal static bool Prints(CardEntity card, OptionalPriceKind kind) => PrintedLines.Of(card).Any(line =>
        LineText.IsUnconditional(line) && line.Face is null && ReadPrice(LineText.Bare(line.RecordText))?.Kind == kind);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (text is not ['A' or 'B' or 'E' or 'T', ..] || card is null) return null;
        var words = LineText.Bare(text);
        if (words == "Bargain") return LineText.IsA(card, "Land") ? null : new LineReading(Name, words);
        if (!LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")) return null;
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
        if (text == "Bargain") return Bargain;
        if (text.StartsWith(Optional, StringComparison.Ordinal) && text.EndsWith('.'))
        {
            var words = text[Optional.Length..^1];
            var cost = words.StartsWith("pay ", StringComparison.Ordinal) && ManaCostFamily.IsFixedCost(words[4..])
                ? new CostDef.Mana(words[4..]) : CastCostRows.ReadSingle(words);
            return cost is CostDef.Mana or CostDef.Sacrifice { Noun: "an artifact", Count: 1 }
                ? new(OptionalPriceKind.Additional, Seq.Of(cost)) : null;
        }
        const string teamwork = "Teamwork ";
        if (text.StartsWith(teamwork, StringComparison.Ordinal))
            return int.TryParse(text.AsSpan(teamwork.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var power)
                && power > 0 && text.AsSpan(teamwork.Length).SequenceEqual(DefinitionLiterals.Number(power))
                ? new(OptionalPriceKind.Teamwork, Seq.Of<CostDef>(new CostDef.TapTotalPower(power))) : null;
        var at = text.AsSpan().IndexOfAny(' ', '—');
        if (at < 0 || !Enum.TryParse<OptionalPriceKind>(text[..at], out var kind)
            || kind is not (OptionalPriceKind.Buyback or OptionalPriceKind.Entwine or OptionalPriceKind.Escalate)) return null;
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
        var costs = CastCostRows.ReadPriceParts(clause[..^1]);
        return costs.Count == 0 || costs.Any(cost => cost is CostDef.Mana) ? null : new(kind, costs);
    }

    internal static string Print(OptionalCastPriceDef price)
    {
        if (price == Bargain) return "Bargain";
        if (price is { Kind: OptionalPriceKind.Teamwork, Costs: [CostDef.TapTotalPower tap] })
            return $"Teamwork {DefinitionLiterals.Number(tap.Power)}";
        if (price.Costs is [var cost])
        {
            if (price.Kind == OptionalPriceKind.Additional)
                return Optional + (cost is CostDef.Mana extra ? $"pay {extra.Cost}" : CastCostRows.Print(cost)) + ".";
            if (cost is CostDef.Mana mana) return $"{price.Kind} {mana.Cost}";
        }
        return $"{price.Kind}—{string.Join(", ", price.Costs.Select(part => CastCostRows.UpperFirst(CastCostRows.Print(part)!)))}.";
    }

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
