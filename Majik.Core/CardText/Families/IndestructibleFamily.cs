using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>A whole indestructible line on a single-face permanent, or the proved deathtouch pair on a creature.</summary>
public sealed class IndestructibleFamily() : WholeLineFamily("indestructible", "CR 702.12", "CR 702.2", "CR 207.2")
{
    internal const string WithDeathtouch = "deathtouch;indestructible";
    private const string Pair = "Deathtouch, indestructible";

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            return null;
        return LineText.Bare(text) switch
        {
            "Indestructible" => new LineReading(Name, "this"),
            Pair when LineText.IsA(card, "Creature") => new LineReading(Name, WithDeathtouch),
            _ => null,
        };
    }

    protected override string? PrintLine(LineReading reading) => reading.Parameters switch
    {
        "this" => "Indestructible",
        WithDeathtouch => Pair,
        _ => null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) => reading.Parameters switch
    {
        "this" => Seq.Of<AbilityDef>(new AbilityDef.Keyword("Indestructible")),
        WithDeathtouch => Seq.Of<AbilityDef>(new AbilityDef.Keyword("Deathtouch"), new AbilityDef.Keyword("Indestructible")),
        _ => null,
    };
}
