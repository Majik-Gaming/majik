using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Sunburst as a printed keyword (CR 702.44a, 207.2). The line installs the keyword, which tells a player paying
/// for the spell and a bot choosing X that colours count; the counters the permanent enters with are registered from the
/// printed word by <see cref="EntersWithCountersBinder"/> (CR 614.1c).</summary>
public sealed class SunburstKeywordFamily : WholeLineFamily
{
    public const string FamilyName = "sunburst";
    private const string Keyword = "Sunburst";
    private static readonly LineReading Reading = new(FamilyName, "1");
    private static readonly Seq<AbilityDef> Abilities = Seq.Of<AbilityDef>(new AbilityDef.Keyword(Keyword));

    public SunburstKeywordFamily() : base(FamilyName, "CR 702.44a", "CR 614.1c") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360547071" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Keyword];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        (LineText.IsA(card, "Artifact") || LineText.IsA(card, "Creature")) && LineText.Bare(text) == Keyword ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => reading == Reading ? Abilities : null;
}
