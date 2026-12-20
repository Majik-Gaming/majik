using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A single-instruction spell where a targeted creature you control deals its power in damage to a
/// targeted creature or planeswalker you don't control. Each slot must still be legal (CR 608.2b).
/// The creature deals the damage using its current power, without a return hit (CR 120.7, 120.8, 208.3, 608.2h).
/// Wording with additional instructions, riders, or other target terms needs its own reading.</summary>
public sealed class CreaturePowerDamageFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "creature-power-damage";
    private const string Dealer = "target creature you control";
    private const string Recipient = "target creature or planeswalker you don't control";
    private const string Damage = " deals damage equal to its power to ";
    private const string Prefix = "Target creature you control" + Damage;
    private const string Partition = "creature-or-planeswalker";
    private static readonly LineReading Reading = new(FamilyName, Partition);
    private static readonly Lazy<SpellDef> Bound = new(Frame);

    public CreaturePowerDamageFamily() : base(FamilyName, "CR 115.1a", "CR 120.7", "CR 120.8", "CR 208.3",
        "CR 601.2c", "CR 608.2b", "CR 608.2h", "CR 707.10") =>
        Info = Info with { Item = "Majik-Gaming/majik#6403", Form = ProofForm.Scenarios };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || card is null || card.Faces.Count != 0 ||
            !LineText.IsInstantOrSorcery(card) || text != PrintLine(Reading) ||
            LineText.UnconditionalParagraph(card, text) is not { Face: null })
            return null;
        return Reading;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading == Reading ? Prefix + Recipient + "." : null;

    public override SpellDef? DefineSpell(LineReading reading) => reading == Reading ? Bound.Value : null;

    private static SpellDef Frame()
    {
        var grammar = Grammar.Engine.Start();
        var dealer = grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(Dealer))!;
        var recipient = grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(Recipient))!;
        return new(Seq.Of(dealer, recipient), new EffectDef.DealDamage(new Affected.Target(1),
            new QuantityDef.TargetPower(0), new Affected.Target(0)));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Effect is not EffectDef.DealDamage { Amount: QuantityDef.TargetPower } damage ||
            spell != Bound.Value || TargetSpecSource.TryWrite(spell.Targets[0]) is not { } dealer ||
            TargetSpecSource.TryWrite(spell.Targets[1]) is not { } recipient) return null;

        var writer = new DefinitionSourceWriter(cardName);
        var effect = $"new EffectDef.DealDamage({damage.Recipient!.SourceIn(writer)}, "
            + $"{damage.Amount.SourceIn(writer)}, {damage.Dealer!.SourceIn(writer)})";
        return AbilitySourceCall.Needing(
            $"Spell(static targets => targets.Target({dealer}).Target({recipient}),\n            {effect})",
            "Majik.Core.Targeting", "Majik.Core.CardText.Families", "Majik.Core.Cards.Types");
    }
}
