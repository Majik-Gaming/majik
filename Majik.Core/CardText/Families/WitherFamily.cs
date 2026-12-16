using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// Standalone Wither on a single-face creature (CR 702.80). The citation carries only "this".
/// The shared keyword writer emits its marker for the intrinsic ability.
/// </summary>
public sealed class WitherFamily : WholeLineFamily
{
    private const string Keyword = "Wither";

    public WitherFamily() : base("wither", "CR 702.80", "CR 120.3d", "CR 207.2")
    {
        Info = Info with { Item = "Majik-Gaming/majik#6449" };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        LineText.Bare(text) == Keyword && card is { Faces.Count: 0 }
            && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
            && LineText.UnconditionalParagraph(card, Keyword) is not null
            ? new LineReading(Name, "this")
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "this", Self: null, Rest: null } ? Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : Seq.Of<AbilityDef>(new AbilityDef.Keyword(Keyword));
}
