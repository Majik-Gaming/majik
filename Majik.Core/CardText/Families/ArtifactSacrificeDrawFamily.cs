using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// An artifact's whole line "{mana}, {T}, Sacrifice this artifact: Draw a card." (also "two" to "five cards"): one activated
/// ability whose three costs are paid in printed order as it is activated (CR 602.2b applying 601.2h) and whose effect is the
/// draw, made by the player who controls the ability as it resolves (CR 109.5, 121.1, 608.2). It is the frame
/// <c>ArtifactSacrificeDraw</c> (#6005), so nothing in this line sacrifices the artifact again as it resolves (CR 400.7,
/// 113.7a). The parameters are <c>mana;count</c>: the cost's symbols as printed ("{W/U}{W/U}{W/U}{W/U}", never an X), then the
/// number of cards. The line is the whole paragraph of a one-faced artifact that no section owns, and its source is called
/// "this artifact" (<see cref="LineReading.Self"/>); the card's own name, another noun, a further cost, a timing restriction or
/// a second sentence is another family's.
/// </summary>
/// <remarks>
/// The <see cref="ActivatedAbilityDef"/> pays mana, taps, then pays <c>CostDef.SacrificeSelf.ThisArtifact</c>.
/// The text binder (<c>OracleActivatedAbilityBinder</c>) and <c>generate-definitions</c> build the same frame, and a card with a
/// named factory keeps its factory. A card with a second line that no family reads stays refused (#5996).
/// </remarks>
public sealed class ArtifactSacrificeDrawFamily : WholeLineFamily, IAbilitySourceWriter
{
    /// <summary>The partition of a line that draws one card.</summary>
    public const string One = "one card";

    /// <summary>The partition of a line that draws several cards for ordinary mana.</summary>
    public const string SeveralPlain = "several cards";

    /// <summary>The partition of a line that draws several cards for hybrid mana.</summary>
    public const string SeveralHybrid = "several cards, hybrid mana";

    /// <summary>What the line calls the artifact (CR 201.5).</summary>
    public const string ThisArtifact = "this artifact";

    private const string CostEnd = ", {T}, Sacrifice " + ThisArtifact;
    private const string Middle = CostEnd + ": ";

    private static readonly Regex Digits = new(@"^[1-5]\z", RegexOptions.CultureInvariant);

    private const string FamilyName = "artifact-sacrifice-draw";

    public ArtifactSacrificeDrawFamily() : base(FamilyName, "CR 602.2b", "CR 601.2h", "CR 701.21a", "CR 121.1",
        "CR 113.7a", "CR 400.7") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5996",
        DependsOn = ["Majik-Gaming/majik#6005", "Majik-Gaming/majik#5998"],
        Form = ProofForm.Scenarios,
        Partitions = [One, SeveralPlain, SeveralHybrid],
    };

    /// <summary>The ability the printed <paramref name="line"/> of <paramref name="card"/> is, or null when the line is not
    /// this family's. The text binder of a card built from its words asks this of each printed activation.</summary>
    internal static ActivatedAbilityDef? Frame(CardEntity card, string line) =>
        Parse(line, card) is { } read ? ArtifactSacrificeDraw.Definition(read.Mana, read.Tap, read.Sacrifice, read.Cards) : null;

    /// <summary>The frame of "{mana}, {T}, Sacrifice this artifact: Draw N cards." with the line's own spelling of its source.</summary>
    internal static ActivatedAbilityDef Frame(string mana, int cards) =>
        ArtifactSacrificeDraw.Definition(new CostDef.Mana(mana), new CostDef.TapSelf(), CostDef.SacrificeSelf.ThisArtifact, cards);

    /// <summary>What <paramref name="frame"/> is when it is exactly this family's frame: its mana, the words its sacrifice is
    /// printed with, and its number of cards; null for any other ability.</summary>
    internal static (string Mana, int Cards)? Of(ActivatedAbilityDef frame) =>
        frame is { Costs: [CostDef.Mana mana, CostDef.TapSelf, CostDef.SacrificeSelf { PrintedReference: ThisArtifact }],
            Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: >= 1 and <= 5 } count } }
        && PayAndTapTargetFamily.IsManaCost(mana.Cost)
        && frame == Frame(mana.Cost, count.Value)
            ? (mana.Cost, count.Value)
            : null;

    /// <summary>The line of <paramref name="frame"/> as printed, for the label of its ability; null for another ability.</summary>
    internal static string? PrintedLine(ActivatedAbilityDef frame) =>
        Of(frame) is { } of ? Line(of.Mana, of.Cards) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && Parse(text, card) is { } read
            ? new LineReading(Name, Parameters(read.Mana.Cost, read.Cards), read.Sacrifice.PrintedReference)
            : null;

    private static (CostDef.Mana Mana, CostDef.TapSelf Tap, CostDef.SacrificeSelf Sacrifice, int Cards)? Parse(string text, CardEntity card)
    {
        var split = text.IndexOf(Middle, StringComparison.Ordinal);
        if (split < 1 || FixedDraw.Read(text[(split + Middle.Length)..]) is not { } cards) return null;
        if (!LineText.HasOneFace(card) || !LineText.IsA(card, "Artifact")) return null;
        var costs = text[..(split + CostEnd.Length)].Split(", ");
        var grammar = Grammar.Engine.Start();
        if (costs.Length != 3 || !PayAndTapTargetFamily.IsManaCost(costs[0])
            || grammar.Read<CostDef.TapSelf>(NodeKind.Cost, new Phrase(costs[1], card)) is not { } tap
            || grammar.Read<CostDef.SacrificeSelf>(NodeKind.Cost, new Phrase(costs[2], card)) is not { } sacrifice) return null;
        // CR 113.6, 711.2, 700.2: a line of a section or a mode holds only in its state.
        if (!PrintedLines.Of(card).Any(l => l.Face is null && l.Text == text && l.Section.Kind == SectionKind.None && !l.IsModal)) return null;
        return (new CostDef.Mana(costs[0]), tap, sacrifice, cards);
    }

    private static string Parameters(string mana, int cards) => $"{mana};{cards.ToString(CultureInfo.InvariantCulture)}";

    private static string Line(string mana, int cards) => $"{mana}{Middle}{FixedDraw.Print(cards)}";

    // The mana and the number of cards a reading carries, as its citation holds them; null when it carries something else.
    private static (string Mana, int Cards)? Carried(LineReading reading)
    {
        if (reading.Family != FamilyName || reading.Self != ThisArtifact || reading.Rest is not null) return null;
        var split = reading.Parameters.LastIndexOf(';');
        if (split < 1 || !Digits.IsMatch(reading.Parameters[(split + 1)..])) return null;
        var mana = reading.Parameters[..split];
        return PayAndTapTargetFamily.IsManaCost(mana)
            ? (mana, int.Parse(reading.Parameters[(split + 1)..], NumberStyles.None, CultureInfo.InvariantCulture))
            : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Carried(reading) is { } carried ? Line(carried.Mana, carried.Cards) : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null : ThisArtifact;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Carried(reading) is { } carried ? Seq.Of<AbilityDef>(Frame(carried.Mana, carried.Cards)) : null;

    // #6076: the call that writes the frame, only for exactly this family's frame (CR 602.2b): the mana as printed, the
    // named "this artifact" sacrifice, and a draw of one to five cards.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && Of(frame) is { } draw
            ? new AbilitySourceCall("WithAbility(ArtifactSacrificeDraw.Definition(new CostDef.Mana("
                + $"{DefinitionLiterals.Literal(draw.Mana)}), new CostDef.TapSelf(), CostDef.SacrificeSelf.ThisArtifact, "
                + $"{DefinitionLiterals.Number(draw.Cards)}))")
            : null;

    // #6145: the line of exactly this family's frame.
    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame ? PrintedLine(frame) : null;

    /// <summary>The partition of a reading of this family.</summary>
    public static string PartitionOf(LineReading reading) =>
        Carried(reading) is not { } carried || carried.Cards == 1 ? One
        : carried.Mana.Contains('/') ? SeveralHybrid
        : SeveralPlain;
}
