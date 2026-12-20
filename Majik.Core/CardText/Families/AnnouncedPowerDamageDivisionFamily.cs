using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Divide damage using the greatest power of creatures the caster controls (CR 107.1b and 601.2d).</summary>
public sealed class AnnouncedPowerDamageDivisionFamily()
    : WholeLineFamily(FamilyName, "CR 107.1b", "CR 109.5", "CR 601.2c", "CR 601.2d", "CR 608.2b", "CR 115.7f"),
        IAbilitySourceWriter
{
    public const string FamilyName = "announced-power-damage-division";
    private const string Parameter = "creatures";
    private const string DamageText = " deals X damage divided as you choose among any number of target creatures, "
        + "where X is the greatest power among creatures you control as you cast this spell.";

    private static readonly SpellDef Frame = new(
        Seq.Of(TargetSpec.CreaturePermanent with { Min = 0, Max = int.MaxValue }),
        new EffectDef.DivideDamage(0, new QuantityDef.InView(Quantity.GreatestPower(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)))));

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        var bare = LineText.Bare(text);
        return bare.EndsWith(DamageText, StringComparison.Ordinal)
            && printed.Face is null && card.Faces.Count == 0 && LineText.IsInstantOrSorcery(card)
            && Normalised(bare, card) == OwnName + DamageText
                ? new LineReading(Name, Parameter, OwnName) : null;
    }

    protected override string SelfOf(CardEntity? card) => OwnName;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Parameter, Self: OwnName, Rest: null } ? OwnName + DamageText : null;

    public override SpellDef? DefineSpell(LineReading reading) => PrintLine(reading) is not null ? Frame : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var effect = spell.Effect.SourceIn(writer);
        if (effect is null) return null;
        writer.Namespaces.Add("Majik.Core.Targeting");
        return AbilitySourceCall.Needing(
            $"Spell(static targets => targets.Target(TargetSpec.CreaturePermanent with {{ Min = 0, Max = int.MaxValue }}),\n            {effect})",
            [.. writer.Namespaces]);
    }
}
