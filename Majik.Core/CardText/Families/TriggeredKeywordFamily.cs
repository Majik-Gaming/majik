using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.1 and 207.2. A standalone keyword that represents one triggered ability.</summary>
public sealed class TriggeredKeywordFamily : WholeLineFamily
{
    public const string FamilyName = "triggered-keyword";

    public TriggeredKeywordFamily() : base(FamilyName, "CR 702.1", "CR 207.2") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360740676" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        var keyword = printed.Text;
        if (!KeywordTriggers.ReadsStandalone(keyword) || printed.Face is not null || card.Faces.Count != 0
            || !LineText.HasOneFace(card))
            return null;

        var creature = LineText.IsA(card, "Creature");
        var permanent = creature || LineText.IsA(card, "Artifact") || LineText.IsA(card, "Enchantment")
            || LineText.IsA(card, "Land") || LineText.IsA(card, "Planeswalker") || LineText.IsA(card, "Battle");
        return creature || permanent && KeywordTriggers.IsOnAnyPermanent(keyword)
            ? new LineReading(Name, keyword)
            : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && KeywordTriggers.ReadsStandalone(reading.Parameters)
            ? reading.Parameters
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } keyword ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(keyword)) : null;
}
