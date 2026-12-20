using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The ordinary whole spell giving controlled creatures trample and a bonus
/// equal to their greatest power (CR 107.1b, 109.5, 611.2c/d, 613.1f, 613.4c).</summary>
public sealed class GreatestPowerGroupPumpFamily()
    : WholeLineFamily(FamilyName, "CR 107.1b", "CR 109.5", "CR 611.2c", "CR 611.2d", "CR 613.1f", "CR 613.4c"),
        IAbilitySourceWriter
{
    public const string FamilyName = "greatest-power-group-pump";

    private const string Keyword = "trample";
    private const string Creatures = "creatures you control";
    private const string Text = $"Until end of turn, {Creatures} gain {Keyword} and get +X/+X, "
        + $"where X is the greatest power among {Creatures}.";

    private static readonly Affected.Each Recipients =
        new(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));

    private static readonly SpellDef Frame = new(default, new EffectDef.WhereX(
        new QuantityDef.InView(Quantity.GreatestPower(Recipients.Filter)),
        new EffectDef.Sequence(Seq.Of(
            EffectDef.Grant(Recipients, "Trample"),
            EffectDef.Pump(Recipients, QuantityDef.AnnouncedX, QuantityDef.AnnouncedX)))));

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Text && card is { Faces.Count: 0 } && LineText.IsInstantOrSorcery(card)
        && LineText.UnconditionalParagraph(card, text) is { Face: null }
            ? new LineReading(Name, Keyword)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Keyword, Self: null, Rest: null } ? Text : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        PrintLine(reading) is not null ? Frame : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {effect})", [.. writer.Namespaces])
            : null;
    }
}
