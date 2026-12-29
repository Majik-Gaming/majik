using Majik.Core.CardData;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>Unconditional, intrinsic blocking restrictions on single-face creatures (CR 509.1b, 604.1, 611.3).</summary>
public sealed class BlockingRestrictionFamily : WholeLineFamily
{
    public const string FamilyName = "blocking-restriction";

    private sealed record Shape(string Parameters, string Suffix, string[] Markers);

    private static readonly Shape[] Shapes =
    [
        new("unblockable", " can't be blocked.", [CombatAbilities.Unblockable]),
        new("cant-block", " can't block.", [CombatAbilities.CantBlock]),
        new("block-only-flyers", " can block only creatures with flying.", [CombatAbilities.CanBlockOnlyFlying]),
        new("cant-block,unblockable", " can't block and can't be blocked.", [CombatAbilities.CantBlock, CombatAbilities.Unblockable]),
    ];

    public BlockingRestrictionFamily() : base(FamilyName, "CR 509.1a–c", "CR 604.1", "CR 611.3", "CR 613.1f", "CR 707.2", "CR 400.7")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#5992",
            Exclusions = [new(Scenario.Replacement, "CR 509.1b, 614.1: checking a declaration is a rules check with no event to replace")],
        };
    }

    internal static bool CanRead(CardEntity card) =>
        LineText.HasOneFace(card) && card.Faces.Count == 0 && LineText.IsA(card, "Creature");

    internal static bool IsUnsectioned(PrintedLine line) =>
        line.Face is null && LineText.IsUnconditional(line);

    private static Shape? Matches(CardEntity card, string text) =>
        Array.Find(Shapes, shape => text.EndsWith(shape.Suffix, StringComparison.Ordinal)
            && Normalised(text, card) == OwnName + shape.Suffix);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || (!text.Contains("can't b", StringComparison.Ordinal)
                && !text.Contains("can block only", StringComparison.Ordinal)) || !CanRead(card)) return null;
        var bare = LineText.Bare(text);
        if (Matches(card, bare) is not { } shape) return null;
        return new(Name, shape.Parameters, Self: bare[..^shape.Suffix.Length]);
    }

    internal static IReadOnlyList<string> MarkersFor(CardEntity card, PrintedLine line) =>
        IsUnsectioned(line) && Matches(card, line.Text) is { } shape ? shape.Markers : [];

    private static Shape? ShapeOf(LineReading reading) =>
        reading is { Self.Length: > 0, Rest: null } && reading.Self != OwnName
            ? Array.Find(Shapes, shape => shape.Parameters == reading.Parameters)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        ShapeOf(reading) is { } shape ? reading.Self + shape.Suffix : null;

    internal static string? Print(Seq<AbilityDef> abilities, string subject) =>
        Array.Find(Shapes, shape => shape.Markers.Select(marker => (AbilityDef)new AbilityDef.Keyword(marker))
            .SequenceEqual(abilities)) is { } matching ? subject + matching.Suffix : null;

    protected override string SelfOf(CardEntity? card) => "This creature";

    // Card records separate citations with commas.
    public override string Cite(LineReading reading) => base.Cite(reading).Replace(',', '+');

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        var reading = base.UnciteCore(citation.Replace('+', ','), card);
        if (reading is null || card is null) return reading;
        return PrintedLines.Of(card).Where(IsUnsectioned).Select(line => Read(card, line.RecordText))
            .FirstOrDefault(found => found?.Parameters == reading.Parameters);
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => reading.Family == Name && ShapeOf(reading) is { } shape
        ? new Seq<AbilityDef>(shape.Markers.Select(marker => (AbilityDef)new AbilityDef.Keyword(marker)))
        : null;
}
