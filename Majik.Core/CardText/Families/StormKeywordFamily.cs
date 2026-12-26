using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Standalone printed storm on a spell (CR 702.40).</summary>
public sealed class StormKeywordFamily : WholeLineFamily
{
    public const string FamilyName = "storm";
    private static readonly LineReading Reading = new(FamilyName, "1");

    public StormKeywordFamily() : base(FamilyName, "CR 702.40", "CR 207.2") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348946133" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [StormHelper.Keyword];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card)
        && !LineText.IsA(card, "Land") && LineText.Bare(text) == StormHelper.Keyword ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? StormHelper.Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(StormHelper.Keyword)) : null;
}
