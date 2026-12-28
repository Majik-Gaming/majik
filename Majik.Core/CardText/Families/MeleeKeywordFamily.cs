using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A line that is wholly the keyword melee on a creature card (CR 702.121a): "Whenever this creature attacks, it gets +1/+1
/// until end of turn for each opponent you attacked with a creature this combat." Each instance triggers separately
/// (CR 702.121b). Reminder text is not rules text (CR 207.2). Melee beside another keyword on one line, or given by another
/// ability, is not this family's. The parameters are "this": the creature that prints it.
/// </summary>
public sealed class MeleeKeywordFamily : WholeLineFamily
{
    public MeleeKeywordFamily() : base("melee", "CR 702.121a", "CR 702.121b") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5694",
        Exclusions = [new ScenarioExclusion(Scenario.Replacement,
            "CR 611.2a, 508.1: the bonus is a continuous effect from a resolving ability, which no replacement effect modifies, "
            + "and the event the ability watches is the turn-based declaration of attackers")],
    };

    private static readonly Regex Reminder = new(@"\s*\([^()]*\)", RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || card.TypeLine.Contains("//", StringComparison.Ordinal)) return null;
        if (!LineText.BeforeDash(card.TypeLine).Contains("Creature", StringComparison.Ordinal)) return null;
        return Reminder.Replace(text, "").Trim() == "Melee" ? new LineReading(Name, "this") : null;
    }

    protected override string? PrintLine(LineReading reading) => reading.Parameters == "this" ? "Melee" : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } keyword ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(keyword)) : null;
}
