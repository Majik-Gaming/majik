using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// "[name] deals N damage to any target." as the one line of an instant or sorcery (CR 120, 115.4). The parameter is N.
/// </summary>
public sealed class DamageToAnyTargetFamily() : WholeLineFamily("damage-to-any-target", "CR 120.3", "CR 115.4"), IAbilitySourceWriter
{
    private const string Target = "any target";

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && text.EndsWith(" damage to any target.", StringComparison.Ordinal)
        && LineText.IsInstantOrSorcery(card)
        && FixedDamagePhrase.Read(Normalised(text, card), Target) is { Source: OwnName } phrase
            ? new LineReading(Name, phrase.Amount)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        FixedDamagePhrase.IsDigits(reading.Parameters) ? FixedDamagePhrase.Print(OwnName, reading.Parameters, Target) : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null
        && int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        && reading.Parameters == DefinitionLiterals.Number(amount)
            ? SpellFor(amount)
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell.Effect is EffectDef.DealDamage { Amount: QuantityDef.Fixed amount } && spell == SpellFor(amount.Value)
            ? AbilitySourceCall.Needing("Spell(static targets => targets.Target(TargetSpec.AnyTarget()),\n"
                + $"            new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed({DefinitionLiterals.Number(amount.Value)})))",
                "Majik.Core.Targeting")
            : null;

    private static SpellDef? SpellFor(int amount) => amount > 0
        ? new(Seq.Of(TargetSpec.AnyTarget()), new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)))
        : null;
}
