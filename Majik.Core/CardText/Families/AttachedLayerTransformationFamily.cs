using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>A transformation that starts on an Aura's attached object in layer 4 and continues in layers 5, 6 and 7b.</summary>
public sealed class AttachedLayerTransformationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "attached-layer-transformation";
    private const string Parameter = "green-elk-3-3";
    private const string Text = "Enchanted creature loses all abilities and is a green Elk creature with base power and toughness 3/3.";

    public AttachedLayerTransformationFamily()
        : base(FamilyName, "CR 205.1a", "CR 303.4", "CR 613.1d", "CR 613.1e", "CR 613.1f", "CR 613.4b", "CR 613.6", "CR 613.7e") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349006602" };

    private static readonly AbilityDef.Static Transform = new(ContinuousEffectDef.Of(Selector.AttachedTo,
        new LayerPart.Type(TypeChange.SetCreatureForm(CardSubtype.Elk)),
        new LayerPart.Color(ColorChange.Set(ManaColor.Green)),
        new LayerPart.Abilities(AbilityChange.RemoveAll),
        new LayerPart.PtSet(PtFormula.Of(3, 3))));

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (LineText.Bare(text) != Text || printed.Face is not null || card.Faces.Count != 0
            || card.Layout is not ("normal" or null) || !LineText.HasOneFace(card)) return null;
        var types = TypeLineParser.Parse(card.TypeLine);
        return types.Types.Contains(CardType.Enchantment) && types.Subtypes.Contains(CardSubtype.Aura)
            && PrintedLines.Of(card).Any(line => line.Text == EnchantCreatureFamily.Keyword && LineText.IsUnconditional(line))
                ? new LineReading(Name, Parameter) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Parameter, Self: null, Rest: null } ? Text : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is not null ? Seq.Of<AbilityDef>(Transform) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) => ability == Transform
        ? AbilitySourceCall.Needing("WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,\n"
            + "            new LayerPart.Type(TypeChange.SetCreatureForm(CardSubtype.Elk)),\n"
            + "            new LayerPart.Color(ColorChange.Set(ManaColor.Green)),\n"
            + "            new LayerPart.Abilities(AbilityChange.RemoveAll),\n"
            + "            new LayerPart.PtSet(PtFormula.Of(3, 3)))))",
            "Majik.Core.Layers", "Majik.Core.Targeting", "Majik.Core.ValueObjects") : null;
}
