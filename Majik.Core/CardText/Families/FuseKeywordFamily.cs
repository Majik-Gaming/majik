using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>Rule 702.102a. Fuse permits one cast of both halves from hand.</summary>
public sealed class FuseKeywordFamily : WholeLineFamily
{
    public const string FamilyName = "fuse";

    public FuseKeywordFamily() : base(FamilyName, "CR 702.102a", "CR 702.102d")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=362630796" };
    }

    internal override bool ReadsFuseSpellPair => true;
    protected override IReadOnlyList<string> RequiredWords { get; } = [SplitCards.FuseKeyword];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && SplitSpellPrinting.IsFuseMarker(text) && SplitSpellPrinting.IsFuseSpellPair(card)
            ? new(Name, FamilyName) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: FamilyName, Self: null, Rest: null } ? SplitCards.FuseKeyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : Seq.Of<AbilityDef>(new AbilityDef.Keyword(SplitCards.FuseKeyword));
}
