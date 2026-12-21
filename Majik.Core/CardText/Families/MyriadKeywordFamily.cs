using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.116, 207.2. A creature's standalone printed Myriad instance.</summary>
public sealed class MyriadKeywordFamily : WholeLineFamily
{
    public const string FamilyName = "myriad";
    private static readonly LineReading Reading = new(FamilyName, "1");

    public MyriadKeywordFamily() : base(FamilyName, "CR 702.116", "CR 508.4", "CR 207.2") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348769493" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
        && LineText.Bare(text) == Myriad.Keyword ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Myriad.Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(Myriad.Keyword)) : null;
}
