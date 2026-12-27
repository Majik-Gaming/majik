using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Standalone rebound on its own instant or sorcery (CR 702.88a, 207.2).</summary>
public sealed class ReboundKeywordFamily : WholeLineFamily
{
    public const string FamilyName = "rebound";
    private static readonly LineReading Reading = new(FamilyName, "1");

    public ReboundKeywordFamily() : base(FamilyName, "CR 702.88", "CR 207.2") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348705527" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Rebound.Keyword];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card)
        && (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
        && LineText.Bare(text) == Rebound.Keyword ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Rebound.Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(Rebound.Keyword)) : null;
}
