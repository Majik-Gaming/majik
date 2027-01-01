using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A graveyard card contributes to counts made by a particular spell (CR 113.6b, 201.2a, 608.2h).</summary>
public sealed class CountAsNamedCardFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "count-as-named-card";
    private const string Start = "If this card is in a graveyard, effects from spells named ";
    private const string Join = " count it as a card named ";

    public CountAsNamedCardFamily() : base(FamilyName, "CR 113.6b", "CR 201.2a", "CR 608.2h") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=365155016",
            Form = ProofForm.PerCardGames,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Join];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var words = text[Start.Length..^1];
        return Parse(words, card) is not null ? new LineReading(Name, words) { NamedSource = NamedQualityWords.SourceFor(text, card) } : null;
    }

    private static CountAsNamedCardDef? Parse(string words, CardEntity? card)
    {
        var at = words.IndexOf(Join, StringComparison.Ordinal);
        if (at < 0 || NamedQualityWords.ReadName(words.AsSpan(0, at), card) is not { } spell
            || NamedQualityWords.ReadName(words.AsSpan(at + Join.Length), card) is not { } counted) return null;
        return new(spell.Name, counted.Name);
    }

    protected override string? PrintLine(LineReading reading) => Parse(reading.Parameters, reading.NamedSource) is { } names
        ? Start + names.Spell + Join + names.CountedName + "." : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => Parse(reading.Parameters, reading.NamedSource) is { } names
        ? Seq.Of<AbilityDef>(names) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is CountAsNamedCardDef names ? AbilitySourceCall.Needing($"WithAbility(new CountAsNamedCardDef("
            + $"{DefinitionLiterals.Literal(names.Spell)}, {DefinitionLiterals.Literal(names.CountedName)}))") : null;
}
