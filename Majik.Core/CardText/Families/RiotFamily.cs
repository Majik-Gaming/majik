using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>The printed Riot keyword on an ordinary creature face (CR 702.136).</summary>
public sealed class RiotFamily : WholeLineFamily
{
    internal const string FamilyName = "riot";
    internal const string Project = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349199799";
    private const string Keyword = RiotReplacement.Keyword;

    public RiotFamily() : base(FamilyName, "CR 702.136", "CR 614.12", "CR 122.6") =>
        Info = Info with { Item = Project };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
        && LineText.Bare(text) == Keyword ? new LineReading(Name, "this") : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "this", Self: null, Rest: null } ? Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(Keyword)) : null;
}
