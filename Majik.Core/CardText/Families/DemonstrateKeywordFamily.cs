using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Standalone printed demonstrate (CR 702.144).</summary>
public sealed class DemonstrateKeywordFamily : WholeLineFamily
{
    public const string FamilyName = "demonstrate";
    private static readonly LineReading Reading = new(FamilyName, "1");

    public DemonstrateKeywordFamily() : base(FamilyName, "CR 702.144", "CR 207.2") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348944814" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Demonstrate.Keyword];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card)
        && !LineText.IsA(card, "Land") && LineText.Bare(text) == Demonstrate.Keyword ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Demonstrate.Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(Demonstrate.Keyword)) : null;
}
