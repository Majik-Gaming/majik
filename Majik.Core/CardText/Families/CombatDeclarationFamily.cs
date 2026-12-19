using Majik.Core.CardData;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>Intrinsic requirements and restrictions on declaration for a single-face creature
/// (CR 506.5, 508.1c, 509.1b–c, 604.1). The line names the creature itself (CR 201.5).</summary>
public sealed class CombatDeclarationFamily : WholeLineFamily
{
    public const string FamilyName = "combat-declaration";

    private sealed record Shape(string Parameters, string Prefix, string Suffix, string[] Markers);

    private const string AllAble = "all-able";
    private const string AllAblePrefix = "All creatures able to block ";
    private const string BlockAloneSuffix = " can't block alone.";
    private const string AttackOrBlockAloneSuffix = " can't attack or block alone.";

    private static readonly Shape[] Shapes =
    [
        new(AllAble, AllAblePrefix, " do so.", [CombatAbilities.AllAbleBlockers]),
        new("cant-block-alone", "", BlockAloneSuffix, [CombatDeclarationRules.CantBlockAloneKeyword]),
        new("cant-attack-or-block-alone", "", AttackOrBlockAloneSuffix,
            [CombatDeclarationRules.CantAttackAloneKeyword, CombatDeclarationRules.CantBlockAloneKeyword]),
    ];

    public CombatDeclarationFamily() : base(FamilyName, "CR 506.5", "CR 508.1c", "CR 509.1a–c", "CR 604.1",
        "CR 611.3", "CR 613.1f", "CR 707.2", "CR 201.5")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#6261",
            Exclusions = [new(Scenario.Replacement, "CR 508.1c, 509.1b–c, 614.1: judging a declaration is a rules check with no event to replace")],
        };
    }

    private static bool MightRead(string? text) => text is not null
        && (text.Contains(AllAblePrefix, StringComparison.Ordinal)
            || text.Contains(BlockAloneSuffix, StringComparison.Ordinal)
            || text.Contains(AttackOrBlockAloneSuffix, StringComparison.Ordinal));

    private static Shape? Match(string bare, CardEntity card)
    {
        foreach (var shape in Shapes)
        {
            if (!bare.StartsWith(shape.Prefix, StringComparison.Ordinal) || !bare.EndsWith(shape.Suffix, StringComparison.Ordinal)
                || bare.Length <= shape.Prefix.Length + shape.Suffix.Length) continue;
            var canonical = shape.Prefix + OwnName + shape.Suffix;
            if (bare != canonical && Normalised(bare, card) == canonical) return shape;
        }
        return null;
    }

    /// <summary>The intrinsic markers in printed order, including repeated requirement instances.</summary>
    internal static IEnumerable<string> PrintedMarkers(CardEntity card)
    {
        if (!MightRead(card.OracleText) || !BlockingRestrictionFamily.CanRead(card)) return [];
        return PrintedLines.Of(card).Where(BlockingRestrictionFamily.IsUnsectioned)
            .SelectMany(line => Match(line.Text, card)?.Markers ?? []);
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !MightRead(text) || !BlockingRestrictionFamily.CanRead(card)) return null;
        var bare = LineText.Bare(text);
        if (Match(bare, card) is not { } shape) return null;
        return PrintedLines.Of(card).Where(line => line.Text == bare).All(BlockingRestrictionFamily.IsUnsectioned)
            ? new(Name, shape.Parameters, Self: bare[shape.Prefix.Length..^shape.Suffix.Length])
            : null;
    }

    private static Shape? ShapeOf(LineReading reading) =>
        reading is { Self.Length: > 0, Rest: null } && reading.Self != OwnName
            ? Array.Find(Shapes, shape => shape.Parameters == reading.Parameters)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        ShapeOf(reading) is { } shape ? shape.Prefix + reading.Self + shape.Suffix : null;

    protected override string SelfOf(CardEntity? card) => "this creature";

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        var reading = base.UnciteCore(citation, card);
        if (reading is null) return null;
        if (card is null) return reading.Parameters == AllAble ? reading : reading with { Self = "This creature" };
        return PrintedLines.Of(card).Where(BlockingRestrictionFamily.IsUnsectioned).Select(line => Read(card, line.RecordText))
            .FirstOrDefault(found => found?.Parameters == reading.Parameters);
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => reading.Family == Name && ShapeOf(reading) is { } shape
        ? new Seq<AbilityDef>(shape.Markers.Select(marker => (AbilityDef)new AbilityDef.Keyword(marker)))
        : null;
}
