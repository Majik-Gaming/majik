using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Discard a card. If you do, draw two cards." as the one paragraph instruction of an instant or sorcery
/// (CR 113.3a, 608.2c, 701.9a), an adventurer card's inset read alone (CR 716.2b, 721.2b). The parameter is the number
/// of cards drawn, one or two.</summary>
public sealed class DiscardThenDrawSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "discard-then-draw-spell";

    public DiscardThenDrawSpellFamily() : base(FamilyName, "CR 113.3a", "CR 608.2c", "CR 701.9a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348802659" };

    protected override bool ReadsInsetFaces => true;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is not { Faces.Count: 0, Layout: null or "normal" } || !LineText.IsInstantOrSorcery(card)) return null;
        var count = text == Print("1") ? "1" : text == Print("2") ? "2" : null;
        return count is null ? null : new(Name, count);
    }

    private static string? Print(string count) => count switch
    {
        "1" => "Discard a card. If you do, draw a card.",
        "2" => "Discard a card. If you do, draw two cards.",
        _ => null,
    };

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } ? Print(reading.Parameters) : null;

    public override SpellDef? DefineSpell(LineReading reading) => PrintLine(reading) is null ? null
        : new(Seq<TargetSpec>.Empty, new EffectDef.DiscardThenDraw(
            new EffectDef.Draw(QuantityDef.Of(reading.Parameters == "1" ? 1 : 2))));

    // The words of a mode that holds this instruction (CR 700.2).
    internal override string? PrintSpell(SpellDef spell, string self) =>
        spell.Targets.Count == 0 ? PrintInstruction(spell.Effect) : null;

    internal static string? PrintInstruction(EffectDef effect) =>
        effect is EffectDef.DiscardThenDraw { Then.Count: QuantityDef.Fixed count }
            ? Print(count.Value == 1 ? "1" : count.Value == 2 ? "2" : "") : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell is not { Targets.Count: 0, Effect: EffectDef.DiscardThenDraw discard }) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return discard.SourceIn(writer) is { } source
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }}, {source})", [.. writer.Namespaces])
            : null;
    }
}
