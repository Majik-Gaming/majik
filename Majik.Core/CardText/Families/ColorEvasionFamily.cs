using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>Standalone creature evasion by color or artifact type (CR 702.13b, 702.36b).</summary>
public sealed class ColorEvasionFamily : WholeLineFamily
{
    public ColorEvasionFamily() : base("color-evasion", "CR 207.2", "CR 509.1b", "CR 702.13", "CR 702.36") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348861668",
            Form = ProofForm.Scenarios,
            Partitions = ["fear", "intimidate"],
            Exclusions =
            [
                new(Scenario.Replacement, "CR 509.1b, 614.1: block legality produces no event to replace", "fear"),
                new(Scenario.Replacement, "CR 509.1b, 614.1: block legality produces no event to replace", "intimidate"),
            ],
        };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || card.Faces.Count != 0) return null;
        var start = text.AsSpan().TrimStart();
        if (!start.StartsWith("Fear", StringComparison.Ordinal) && !start.StartsWith("Intimidate", StringComparison.Ordinal))
            return null;
        var marker = LineText.Bare(text);
        if (marker is not ("Fear" or "Intimidate") || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")
            || LineText.UnconditionalParagraph(card, marker) is not { Face: null })
            return null;
        return new LineReading(Name, marker.ToLowerInvariant());
    }

    protected override string? PrintLine(LineReading reading) => reading is { Self: null, Rest: null }
        ? reading.Parameters switch { "fear" => "Fear", "intimidate" => "Intimidate", _ => null }
        : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } marker ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(marker)) : null;
}
