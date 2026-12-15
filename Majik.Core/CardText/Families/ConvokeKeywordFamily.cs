using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>Standalone Convoke on a spell (CR 702.51). The definition supplies the marker read during payment.</summary>
public sealed class ConvokeKeywordFamily : WholeLineFamily
{
    private const string Keyword = "Convoke";
    private static readonly string[] SpellTypes =
        ["Artifact", "Battle", "Creature", "Enchantment", "Instant", "Planeswalker", "Sorcery"];

    public ConvokeKeywordFamily() : base("convoke", "CR 207.2", "CR 601.2f–h", "CR 702.51")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#5968" };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.AsSpan().TrimStart().StartsWith(Keyword, StringComparison.Ordinal)
            || LineText.Bare(text) != Keyword || !LineText.HasOneFace(card) || card.Faces.Count > 1
            || LineText.IsA(card, "Land") || !SpellTypes.Any(type => LineText.IsA(card, type)))
            return null;

        // A keyword printed only within a level, chapter or other section is conditional.
        if (PrintedLines.Of(card).Any(line => line.Text == Keyword && line.Section.Kind != SectionKind.None)) return null;
        return new LineReading(Name, Name);
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Parameters == Name && reading.Self is null && reading.Rest is null ? Keyword : null;

    // CombatKeywordFamily supplies the shared source writer for parameterless keyword markers.
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } marker ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(marker)) : null;
}
