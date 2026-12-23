using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"You draw two cards and lose 2 life.", "Target player loses 3 life and you gain 3 life.": two or more
/// instructions as a paragraph of an instant or sorcery with one face (CR 113.3a), done in the order printed (CR 608.2c) with no
/// state-based action or priority between them (CR 704.3). A spell whose every target is illegal as it resolves does none
/// of them (CR 608.2b). The reading is <see cref="OrderedSteps"/>'s. The parameters are the paragraph in lower
/// case without its period, each comma written as a semicolon, since a citation holds no comma.</summary>
public sealed class OrderedStepsSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "ordered-steps-spell";

    public OrderedStepsSpellFamily() : base(FamilyName, "CR 113.3a", "CR 119.3", "CR 121.1", "CR 608.2b", "CR 608.2c",
        "CR 704.3") => Info = Info with { Item = OrderedSteps.Item };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        // Keep catalog misses out of the grammar.
        text.EndsWith('.') && !text.Contains(';') && text.Contains(" life", StringComparison.Ordinal)
        && card is { Faces.Count: 0, Layout: null or "normal" } && LineText.HasOneFace(card)
        && (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
        && ReadSpell(SliceInfo.Lower(text[..^1]), card) is not null && Print(text[..^1]) == text
            ? new LineReading(Name, SliceInfo.Lower(text[..^1]).Replace(',', ';'))
            : null;

    private static string Print(string words) => SliceInfo.Sentence(SliceInfo.Lower(words)) + ".";

    // The instructions read whole and rendered back, so no word of the paragraph is dropped.
    private static SpellDef? ReadSpell(string words, CardEntity? card)
    {
        var session = Grammar.Engine.Start(card);
        return OrderedSteps.Read(new Phrase(words, card), session) is { } steps
            && OrderedSteps.Render(steps, session) == words
                ? new SpellDef(new Seq<TargetSpec>(session.Targets), steps) : null;
    }

    private SpellDef? Spell(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } && !reading.Parameters.Contains(',')
            ? ReadSpell(reading.Parameters.Replace(';', ','), card: null) : null;

    protected override string? PrintLine(LineReading reading) =>
        Spell(reading) is null ? null : SliceInfo.Sentence(reading.Parameters.Replace(';', ',')) + ".";

    public override SpellDef? DefineSpell(LineReading reading) =>
        Spell(reading) is { } spell && Source(spell) is not null ? spell : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell.Effect is EffectDef.Instructions steps && !SpellParagraphs.IsComposed(spell)
        && steps.Steps.All(OrderedSteps.Independent)
            ? Source(spell) : null;

    private static AbilitySourceCall? Source(SpellDef spell)
    {
        var writer = new DefinitionSourceWriter(string.Empty);
        if (spell.Effect.SourceIn(writer) is not { } effect) return null;
        var targets = spell.Targets.Select(TargetSpecSource.TryWrite).ToArray();
        if (targets.Contains(null)) return null;
        var declare = targets switch
        {
            [] => "static _ => { }",
            [var one] => $"static targets => targets.Target({one})",
            _ => $"static targets => {{ {string.Concat(targets.Select(target => $"targets.Target({target}); "))}}}",
        };
        string[] imports = targets.Length == 0 ? [.. writer.Namespaces] : ["Majik.Core.Targeting", .. writer.Namespaces];
        return AbilitySourceCall.Needing($"Spell({declare},\n            {effect})", imports);
    }
}
