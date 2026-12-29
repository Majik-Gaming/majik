using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>Fixed rampage on a creature. Each printed instance gives its own trigger (CR 702.23).</summary>
public sealed class RampageKeywordFamily : WholeLineFamily
{
    public RampageKeywordFamily() : base("rampage", "CR 702.23", "CR 509.3c") => Info = Info with
    {
        Item = "Majik-Gaming/majik#3963",
        Form = ProofForm.Scenarios,
        Exclusions = [new(Scenario.Replacement, "CR 702.23b, 611.2, 614.1: the power and toughness effect creates no event to replace")],
    };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["Rampage "];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        NumberedCombatKeywordLine.Read(Name, Rampage.Keyword, text, card);

    protected override string? PrintLine(LineReading reading) => NumberedCombatKeywordLine.Print(reading, Rampage.Keyword);

    public override Seq<AbilityDef>? Define(LineReading reading) => NumberedCombatKeywordLine.Define(reading, Name, Rampage.Keyword);
}
