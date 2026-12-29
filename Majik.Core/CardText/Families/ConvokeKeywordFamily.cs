using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game.Casting;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>Spell payment keywords (CR 702.51, 702.66, 702.126, 702.132).</summary>
public sealed class ConvokeKeywordFamily : WholeLineFamily
{
    private static readonly string[] Keywords = [.. TotalCostPayments.Kinds.Select(kind => kind.Keyword), Assist.Keyword];
    private static readonly string[] SpellTypes =
        ["Artifact", "Battle", "Creature", "Enchantment", "Instant", "Planeswalker", "Sorcery"];

    public ConvokeKeywordFamily() : base("convoke", "CR 207.2", "CR 601.2f–h", "CR 702.51", "CR 702.66", "CR 702.126", "CR 702.132")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#5968" };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !BeginsWithKeyword(text)) return null;
        var bare = LineText.Bare(text);
        var reading = new LineReading(Name, bare.Replace(", ", ";", StringComparison.Ordinal).ToLowerInvariant());
        if (PrintLine(reading) != bare || !LineText.HasOneFace(card) || card.Faces.Count > 1
            || LineText.IsA(card, "Land") || !SpellTypes.Any(type => LineText.IsA(card, type)))
            return null;

        // CR 113.6: a marker printed in a level, chapter or other section is conditional.
        if (PrintedLines.Of(card).Any(line => line.Text == bare && line.Section.Kind != SectionKind.None)) return null;
        return reading;
    }

    private static bool BeginsWithKeyword(string text)
    {
        var start = text.AsSpan().TrimStart();
        foreach (var keyword in Keywords)
            if (start.StartsWith(keyword, StringComparison.Ordinal)) return true;
        return false;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null) return null;
        var keywords = reading.Parameters.Split(';');
        if (keywords.Any(word => !Keywords.Contains(word, StringComparer.OrdinalIgnoreCase))
            || keywords.Distinct(StringComparer.OrdinalIgnoreCase).Count() != keywords.Length
            || keywords.Any(word => word != word.ToLowerInvariant()))
            return null;
        keywords[0] = Capitalise(keywords[0]);
        return string.Join(", ", keywords);
    }

    // CombatKeywordFamily supplies the shared source writer for parameterless keyword markers.
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : new Seq<AbilityDef>(
            reading.Parameters.Split(';').Select(word => (AbilityDef)new AbilityDef.Keyword(Capitalise(word))));

    private static string Capitalise(string word) => char.ToUpperInvariant(word[0]) + word[1..];
}
