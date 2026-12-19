using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// An artifact's whole line "{mana}, {T}, Sacrifice this artifact: Draw a card." (also "two" to "five cards"),
/// or "Sacrifice this artifact: Draw a card.": one activated ability whose costs are paid in printed order (CR 602.2b, 601.2h).
/// The player who controls the ability draws as it resolves (CR 109.5, 121.1, 608.2). It is the frame
/// <c>ArtifactSacrificeDraw</c> (#6005), so nothing in this line sacrifices the artifact again as it resolves (CR 400.7,
/// 113.7a). The parameters are <c>mana;count</c>: the cost's symbols as printed ("{W/U}{W/U}{W/U}{W/U}", never an X), then the
/// number of cards. A sacrifice alone has an empty mana field. The line is an unsectioned paragraph of a one-faced artifact
/// and refers to its source as "this artifact" (<see cref="LineReading.Self"/>).
/// </summary>
/// <remarks>
/// The <see cref="ActivatedAbilityDef"/> pays any printed mana and tap costs, then pays <c>CostDef.SacrificeSelf.ThisArtifact</c>.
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

    /// <summary>The partition whose only cost is sacrificing the source.</summary>
    public const string SacrificeOnly = "no mana, no tap";

    /// <summary>What the line calls the artifact (CR 201.5).</summary>
    public const string ThisArtifact = "this artifact";

    private const string CostEnd = ", {T}, Sacrifice " + ThisArtifact;
    private const string Middle = CostEnd + ": ";
    private const string SacrificeOnlyLine = "Sacrifice " + ThisArtifact + ": Draw a card.";

    private static readonly Regex Digits = new(@"^[1-5]\z", RegexOptions.CultureInvariant);

    private const string FamilyName = "artifact-sacrifice-draw";

    public ArtifactSacrificeDrawFamily() : base(FamilyName, "CR 602.2b", "CR 601.2h", "CR 701.21a", "CR 121.1",
        "CR 113.7a", "CR 400.7") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5996",
        DependsOn = ["Majik-Gaming/majik#6005", "Majik-Gaming/majik#5998"],
        Form = ProofForm.Scenarios,
        Partitions = [One, SeveralPlain, SeveralHybrid, SacrificeOnly],
    };

    /// <summary>The ability the printed <paramref name="line"/> of <paramref name="card"/> is, or null when the line is not
    /// this family's. The text binder of a card built from its words asks this of each printed activation.</summary>
    internal static ActivatedAbilityDef? Frame(CardEntity card, string line) =>
        Parse(line, card) is { } read ? Frame(read.Mana, read.Cards) : null;

    /// <summary>The frame with the line's printed costs and source reference.</summary>
    internal static ActivatedAbilityDef Frame(string mana, int cards) =>
        mana.Length == 0
            ? ArtifactSacrificeDraw.Definition(CostDef.SacrificeSelf.ThisArtifact, cards)
            : ArtifactSacrificeDraw.Definition(new CostDef.Mana(mana), new CostDef.TapSelf(), CostDef.SacrificeSelf.ThisArtifact, cards);

    /// <summary>What <paramref name="frame"/> is when it is exactly this family's frame: its mana, the words its sacrifice is
    /// printed with, and its number of cards; null for any other ability.</summary>
    internal static (string Mana, int Cards)? Of(ActivatedAbilityDef frame)
    {
        if (frame.Effect is not EffectDef.Draw { Count: QuantityDef.Fixed { Value: >= 1 and <= 5 } count }) return null;
        var mana = frame.Costs switch
        {
            [CostDef.SacrificeSelf { PrintedReference: ThisArtifact }] when count.Value == 1 => "",
            [CostDef.Mana cost, CostDef.TapSelf, CostDef.SacrificeSelf { PrintedReference: ThisArtifact }]
                when PayAndTapTargetFamily.IsManaCost(cost.Cost) => cost.Cost,
            _ => null,
        };
        return mana is not null && frame == Frame(mana, count.Value) ? (mana, count.Value) : null;
    }

    /// <summary>The line of <paramref name="frame"/> as printed, for the label of its ability; null for another ability.</summary>
    internal static string? PrintedLine(ActivatedAbilityDef frame) =>
        Of(frame) is { } of ? Line(of.Mana, of.Cards) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && Parse(text, card) is { } read
            ? new LineReading(Name, Parameters(read.Mana, read.Cards), ThisArtifact)
            : null;

    private static (string Mana, int Cards)? Parse(string text, CardEntity card)
    {
        if (text == SacrificeOnlyLine)
            return IsPrintedArtifactLine(text, card) ? ("", 1) : null;

        var split = text.IndexOf(Middle, StringComparison.Ordinal);
        if (split < 1 || FixedDraw.Read(text[(split + Middle.Length)..]) is not { } cards) return null;
        if (!IsPrintedArtifactLine(text, card)) return null;
        var costs = text[..(split + CostEnd.Length)].Split(", ");
        var grammar = Grammar.Engine.Start();
        if (costs.Length != 3 || !PayAndTapTargetFamily.IsManaCost(costs[0])
            || grammar.Read<CostDef.TapSelf>(NodeKind.Cost, new Phrase(costs[1], card)) is null
            || grammar.Read<CostDef.SacrificeSelf>(NodeKind.Cost, new Phrase(costs[2], card)) is null) return null;
        return (costs[0], cards);
    }

    // CR 113.6, 711.2, 700.2: a line of a section or a mode holds only in its state.
    private static bool IsPrintedArtifactLine(string text, CardEntity card) =>
        LineText.HasOneFace(card) && LineText.IsA(card, "Artifact")
        && PrintedLines.Of(card).Any(l => l.Face is null && l.Text == text && l.Section.Kind == SectionKind.None && !l.IsModal);

    private static string Parameters(string mana, int cards) => $"{mana};{cards.ToString(CultureInfo.InvariantCulture)}";

    private static string Line(string mana, int cards) =>
        mana.Length == 0 ? SacrificeOnlyLine : $"{mana}{Middle}{FixedDraw.Print(cards)}";

    // The mana and the number of cards a reading carries, as its citation holds them; null when it carries something else.
    private static (string Mana, int Cards)? Carried(LineReading reading)
    {
        if (reading.Family != FamilyName || reading.Self != ThisArtifact || reading.Rest is not null) return null;
        var split = reading.Parameters.LastIndexOf(';');
        if (split < 0 || !Digits.IsMatch(reading.Parameters[(split + 1)..])) return null;
        var mana = reading.Parameters[..split];
        var cards = int.Parse(reading.Parameters[(split + 1)..], NumberStyles.None, CultureInfo.InvariantCulture);
        return (mana.Length == 0 ? cards == 1 : PayAndTapTargetFamily.IsManaCost(mana)) ? (mana, cards) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Carried(reading) is { } carried ? Line(carried.Mana, carried.Cards) : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null : ThisArtifact;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Carried(reading) is { } carried ? Seq.Of<AbilityDef>(Frame(carried.Mana, carried.Cards)) : null;

    // #6076: the call that writes the frame, only for exactly this family's frame (CR 602.2b): the mana as printed, the
    // named "this artifact" sacrifice, and a draw of one to five cards.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || Of(frame) is not { } draw) return null;
        var payment = draw.Mana.Length == 0 ? ""
            : $"new CostDef.Mana({DefinitionLiterals.Literal(draw.Mana)}), new CostDef.TapSelf(), ";
        return new AbilitySourceCall($"WithAbility(ArtifactSacrificeDraw.Definition({payment}CostDef.SacrificeSelf.ThisArtifact, "
            + $"{DefinitionLiterals.Number(draw.Cards)}))");
    }

    // #6145: the line of exactly this family's frame.
    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame ? PrintedLine(frame) : null;

    /// <summary>The partition of a reading of this family.</summary>
    public static string PartitionOf(LineReading reading) =>
        Carried(reading) is not { } carried ? One
        : carried.Mana.Length == 0 ? SacrificeOnly
        : carried.Cards == 1 ? One
        : carried.Mana.Contains('/') ? SeveralHybrid
        : SeveralPlain;
}
