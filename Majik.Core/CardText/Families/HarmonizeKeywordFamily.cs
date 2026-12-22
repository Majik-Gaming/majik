using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// CR 702.180: "Harmonize {cost}" as a paragraph of a one-face instant or sorcery. The parameter is the cost in braces,
/// {X} included. The definition records the cost the graveyard cast is offered for and the keyword marker.
/// </summary>
public sealed class HarmonizeKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "harmonize-keyword";

    public HarmonizeKeywordFamily() : base(FamilyName, "CR 702.180a", "CR 702.180b", "CR 601.2b", "CR 601.2f") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350720496",
            Form = ProofForm.Scenarios,
        };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || card.Faces.Count > 1
            || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))) return null;
        var line = LineText.Bare(text);
        var head = HarmonizeDef.KeywordName + " ";
        return line.StartsWith(head, StringComparison.Ordinal) && HarmonizeDef.IsCost(line[head.Length..])
            ? new LineReading(Name, line[head.Length..])
            : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is null && reading.Rest is null && HarmonizeDef.IsCost(reading.Parameters)
            ? $"{HarmonizeDef.KeywordName} {reading.Parameters}"
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(new HarmonizeDef(reading.Parameters)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is HarmonizeDef harmonize
            ? AbilitySourceCall.Needing($"WithAbility(new HarmonizeDef(\"{harmonize.Cost}\"))")
            : null;
}
