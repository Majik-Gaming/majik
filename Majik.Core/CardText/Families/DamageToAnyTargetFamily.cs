using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// "[name] deals N damage to any target." as a spell paragraph of a one-face instant or sorcery (CR 115.4, 120.3), read by
/// <see cref="SpellLineFamily"/>. The parameter is N.
/// </summary>
public sealed class DamageToAnyTargetFamily() : SpellLineFamily("damage-to-any-target", "CR 120.3", "CR 115.4")
{
    private const string Target = "any target";

    private protected override bool Candidate(string paragraph) =>
        paragraph.Contains(" damage to any target.", StringComparison.Ordinal);

    // The citation was written from the line with the card's name as the mark.
    private protected override string Words(string paragraph, CardEntity face) => Normalised(paragraph[..^1], face);

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) =>
        FixedDamagePhrase.Read(words.Text + ".", Target) is { Source: OwnName } phrase
        && int.TryParse(phrase.Amount, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        && amount > 0 && phrase.Amount == DefinitionLiterals.Number(amount)
            ? new EffectDef.DealDamage(new Affected.Target(grammar.DeclareTarget(TargetSpec.AnyTarget())),
                new QuantityDef.Fixed(amount))
            : null;

    private protected override bool Accepts(SpellDef spell) =>
        spell.Effect is EffectDef.DealDamage { Amount: QuantityDef.Fixed { Value: > 0 } amount }
        && spell == new SpellDef(Seq.Of(TargetSpec.AnyTarget()), new EffectDef.DealDamage(new Affected.Target(0), amount));

    private protected override string PartitionOfFrame(SpellDef spell) => "";

    private static string AmountIn(SpellDef spell) =>
        DefinitionLiterals.Number(((QuantityDef.Fixed)((EffectDef.DealDamage)spell.Effect).Amount).Value);

    private protected override string Parameters(string partition, SpellDef spell, string words) => AmountIn(spell);

    private protected override string? Instruction(LineReading reading) =>
        FixedDamagePhrase.IsDigits(reading.Parameters)
            ? FixedDamagePhrase.Print(OwnName, reading.Parameters, Target)[..^1] : null;

    // Its own citation words keep the mark; printed words name the card.
    internal override string? PrintSpell(SpellDef spell, string self) =>
        Accepts(spell) ? FixedDamagePhrase.Print(self, AmountIn(spell), Target) : null;

    private protected override string? Render(SpellDef spell, string self) =>
        FixedDamagePhrase.Print(OwnName, AmountIn(spell), Target)[..^1];
}
