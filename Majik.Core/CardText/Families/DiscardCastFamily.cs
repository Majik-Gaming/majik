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

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        ReadFrame(LineText.Bare(text)) is not null && (card is null || LineText.HasOneFace(card))
            ? new LineReading(Name, LineText.Bare(text)) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is null && reading.Rest is null && ReadFrame(reading.Parameters) is not null
            ? reading.Parameters : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } line && ReadFrame(line) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static DiscardCastDef? ReadFrame(string line)
    {
        if (line.StartsWith(Madness, StringComparison.Ordinal)
            && IsSupportedPrice(DiscardCastKind.Madness, line[Madness.Length..]))
            return new(DiscardCastKind.Madness, line[Madness.Length..]);
        if (line.StartsWith(Mayhem, StringComparison.Ordinal)
            && IsSupportedPrice(DiscardCastKind.Mayhem, line[Mayhem.Length..]))
            return new(DiscardCastKind.Mayhem, line[Mayhem.Length..]);
        return null;
    }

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
            if (line.StartsWith(Madness, StringComparison.Ordinal)
                && ManaCostFamily.IsCost(line[Madness.Length..]))
                return ManaCost.Parse(line[Madness.Length..]);
            if (line == "Madness—Pay six {C}.") return ManaCost.Parse("{C}{C}{C}{C}{C}{C}");
        }
        return null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is DiscardCastDef cast
            ? new AbilitySourceCall($"WithAbility(new DiscardCastDef(DiscardCastKind.{cast.Kind}, {DefinitionLiterals.Literal(cast.Price)}))")
            : null;
}
