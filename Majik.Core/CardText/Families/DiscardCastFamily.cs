using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

/// <summary>CR 702.35, 702.187. The entire keyword line and a fixed alternative mana cost.</summary>
public sealed class DiscardCastFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "discard-cast";
    private const string Madness = "Madness ";
    private const string Mayhem = "Mayhem ";

    public DiscardCastFamily() : base(FamilyName, "CR 702.35a", "CR 702.187b", "CR 118.9") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=353011387" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["{"];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!HasHeader(text) || card is not null && !LineText.HasOneFace(card)) return null;
        var line = LineText.Bare(text);
        return ReadFixed(line) is null ? null : new LineReading(Name, line);
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is null && reading.Rest is null && ReadFixed(reading.Parameters) is not null
            ? reading.Parameters : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null
        && ReadFixed(reading.Parameters) is { } frame
            ? Seq.Of<AbilityDef>(new DiscardCastDef(frame.Kind, new CostDef.Mana(frame.Price))) : null;

    private static bool HasHeader(string text) =>
        text.StartsWith(Madness, StringComparison.Ordinal) || text.StartsWith(Mayhem, StringComparison.Ordinal);

    private static (DiscardCastKind Kind, string Price)? ReadFixed(string line) =>
        Parts(line) is { } parts && IsSupportedPrice(parts.Kind, parts.Price) ? parts : null;

    private static (DiscardCastKind Kind, string Price)? Parts(string line) =>
        line.StartsWith(Madness, StringComparison.Ordinal) ? (DiscardCastKind.Madness, line[Madness.Length..])
        : line.StartsWith(Mayhem, StringComparison.Ordinal) ? (DiscardCastKind.Mayhem, line[Mayhem.Length..]) : null;

    internal static bool IsSupportedPrice(DiscardCastKind kind, string price) =>
        kind is DiscardCastKind.Madness or DiscardCastKind.Mayhem && ManaCostFamily.IsFixedCost(price);

    // Existing factory cards use the same grammar on their physical face. Preserve the
    // legacy X and six-colorless offers while those cards still use their own spell bodies.
    internal static ManaCost? ReadLegacyMadness(string? oracle)
    {
        if (oracle?.Contains("Madness", StringComparison.Ordinal) != true) return null;
        foreach (var text in oracle.Split('\n'))
        {
            var line = LineText.Bare(text);
            if (Parts(line) is { Kind: DiscardCastKind.Madness, Price: var price } && ManaCostFamily.IsCost(price))
                return ManaCost.Parse(price);
            if (line == "Madness—Pay six {C}.") return ManaCost.Parse("{C}{C}{C}{C}{C}{C}");
        }
        return null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not DiscardCastDef cast) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var price = ActivationCostSource.Write(cast.Price, cardName, namespaces);
        return price is null ? null
            : AbilitySourceCall.Needing($"WithAbility(new DiscardCastDef(DiscardCastKind.{cast.Kind}, {price}))", [.. namespaces]);
    }
}
