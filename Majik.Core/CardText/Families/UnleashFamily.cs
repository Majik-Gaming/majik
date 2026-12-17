using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// Reads bare Unleash on a single creature face (CR 702.98a). The marker provides both
/// the optional entry counter and the live blocking restriction.
/// </summary>
public sealed class UnleashFamily : WholeLineFamily
{
    private const string Keyword = UnleashReplacement.Keyword;

    public UnleashFamily() : base("unleash", "CR 702.98a", "CR 614.12", "CR 509.1b", "CR 207.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#6453" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (text != Keyword && !text.StartsWith("Unleash (", StringComparison.Ordinal)) return null;
        if (card is null || card.Faces.Count > 1 || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")
            || LineText.Bare(text) != Keyword || LineText.UnconditionalParagraph(card, Keyword) is null) return null;

        return new LineReading(Name, "this");
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "this", Self: null, Rest: null } ? Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(Keyword)) : null;
}
