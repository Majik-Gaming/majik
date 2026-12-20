using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>An Equipment's attached bonus reads the current mana values of its controller's commanders.</summary>
public sealed class EquippedCommanderManaValueFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "equipped-commander-mana-value";
    private const string Parameters = "greatest";
    private const string Line = "Equipped creature gets +X/+X, where X is the greatest mana value among your commanders.";

    private static readonly AbilityDef.Static Bonus = new(ContinuousEffectDef.Of(Selector.AttachedTo,
        new LayerPart.PtModify(PtFormula.Each(Quantity.YourGreatestCommanderManaValue))));

    public EquippedCommanderManaValueFamily() : base(FamilyName, "CR 109.5", "CR 202.3", "CR 301.5", "CR 613.4c", "CR 903.3e") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348990918" };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && LineText.Bare(text) == Line
            && TypeLineParser.Parse(card.TypeLine).Subtypes.Contains(CardSubtype.Equipment)
                ? new LineReading(Name, Parameters) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: Parameters, Self: null, Rest: null } ? Line : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(Bonus) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability == Bonus
            ? AbilitySourceCall.Needing("WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,\n"
                + "            new LayerPart.PtModify(PtFormula.Each(Quantity.YourGreatestCommanderManaValue)))))",
                "Majik.Core.Layers", "Majik.Core.Targeting")
            : null;
}
