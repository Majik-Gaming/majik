using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// Reads an unconditional, standalone Undying paragraph on a single creature face
/// (CR 702.93a, 207.2). Grants and other abilities containing the word are separate lines.
/// </summary>
public sealed class UndyingFamily : WholeLineFamily
{
    public UndyingFamily() : base("undying", "CR 702.93a", "CR 702.93b", "CR 207.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#6455" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (text != UndyingFactory.Keyword && !text.StartsWith("Undying (", StringComparison.Ordinal)) return null;
        if (card is null || card.Faces.Count > 1 || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")
            || LineText.Bare(text) != UndyingFactory.Keyword
            || LineText.UnconditionalParagraph(card, UndyingFactory.Keyword) is null) return null;

        return new LineReading(Name, "this");
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "this", Self: null, Rest: null } ? UndyingFactory.Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(UndyingFactory.Keyword)) : null;
}
