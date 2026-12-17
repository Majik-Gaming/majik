using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// The six standalone subtype landwalks, on a single-face creature or a Vehicle with crew (CR 702.14, 702.122a).
/// The citation names the concrete marker in lowercase. Conditional sections, keyword lists and grants have their own readings.
/// </summary>
public sealed class LandwalkFamily : WholeLineFamily
{
    public LandwalkFamily() : base("landwalk", "CR 207.2", "CR 509.1b", "CR 702.14")
    {
        Info = Info with
        {
            Item = "Majik-Gaming/majik#4891",
            Form = ProofForm.Scenarios,
            Exclusions = [new(Scenario.Replacement, "CR 509.1b, 614.1: a static block restriction produces no event")],
        };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains("walk", StringComparison.Ordinal)) return null;
        var bare = LineText.Bare(text);
        if (Landwalk.Find(bare) is not { } walk || walk.Marker != bare
            || !LineText.HasOneFace(card) || card.Faces.Count != 0
            || LineText.UnconditionalParagraph(card, bare) is not { Face: null }
            || (!LineText.IsA(card, "Creature") && !CrewFamily.Crews(card))) return null;

        return new LineReading(Name, walk.Marker.ToLowerInvariant());
    }

    protected override string? PrintLine(LineReading reading) =>
        Landwalk.Find(reading.Parameters) is { } walk && walk.Marker.ToLowerInvariant() == reading.Parameters
            ? walk.Marker
            : null;

    // CombatKeywordFamily supplies the shared source writer for parameterless keyword markers.
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } marker ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(marker)) : null;
}
