using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>CR 702.179a, 704.5aa. A permanent with this static ability can start its controller's speed.</summary>
public sealed class StartYourEnginesFamily : WholeLineFamily
{
    public StartYourEnginesFamily() : base("start-your-engines", "CR 702.179a", "CR 704.5aa") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360861733",
    };

    protected override IReadOnlyList<string> RequiredWords { get; } = [SpeedRules.Start];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && LineText.Bare(text) == SpeedRules.Start
            ? new(Name, "start") : null;

    protected override string? PrintLine(LineReading reading) => reading.Parameters == "start" ? SpeedRules.Start : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(SpeedRules.Start)) : null;
}
