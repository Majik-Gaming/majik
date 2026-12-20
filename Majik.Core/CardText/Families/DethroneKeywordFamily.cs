using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.105. An ordinary paragraph that consists of the keyword dethrone.</summary>
public sealed class DethroneKeywordFamily : WholeLineFamily
{
    public const string FamilyName = "dethrone";
    private static readonly LineReading Reading = new(FamilyName, "1");

    public DethroneKeywordFamily() : base(FamilyName, "CR 702.105", "CR 508.3a", "CR 207.2") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349159574" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
        && LineText.Bare(text) == Dethrone.Keyword ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Dethrone.Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(Dethrone.Keyword)) : null;
}
