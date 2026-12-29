using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Evolve as a printed keyword (CR 702.100, 207.2). Reminder text has no effect on the definition.</summary>
public sealed class EvolveKeywordFamily : WholeLineFamily
{
    public const string FamilyName = "evolve";
    private static readonly LineReading Reading = new(FamilyName, "1");
    private static readonly Seq<AbilityDef> Abilities = Seq.Of<AbilityDef>(new AbilityDef.Keyword(Evolve.Keyword));

    public EvolveKeywordFamily() : base(FamilyName, "CR 702.100", "CR 603.4", "CR 608.2h") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462103" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Evolve.Keyword];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        LineText.IsA(card, "Creature") && LineText.Bare(text) == Evolve.Keyword ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Evolve.Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => reading == Reading ? Abilities : null;
}
