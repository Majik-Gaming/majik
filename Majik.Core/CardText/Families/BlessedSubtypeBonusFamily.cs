using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A creature subtype gets a fixed bonus while its controller has the city's blessing (CR 611.3a, 702.131c).</summary>
public sealed class BlessedSubtypeBonusFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "blessed-subtype-bonus";
    private const string Suffix = " as long as you have the city's blessing.";

    // This is the proved shape. It admits controlled Saprolings, including an
    // effective subtype from a type change, and no other recipient.
    private static readonly ObjectFilter Recipients = ObjectFilter.Is(CardSubtype.Saproling) & ObjectFilter.YouControl;
    private static readonly AbilityDef.Static Bonus = new(ContinuousEffectDef.Of(
        Selector.Permanents(Recipients & ObjectFilter.YouHaveTheCitysBlessing),
        new LayerPart.PtModify(PtFormula.Of(2, 2))));

    public BlessedSubtypeBonusFamily() : base(FamilyName, "CR 205.3m", "CR 611.3a", "CR 613.4c", "CR 702.131c")
    {
        Info = Info with { Item = PermanentAscendFamily.Item };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        ReadsClause(LineText.Bare(text), card) ? new LineReading(Name, "Saproling +2/+2") : null;

    internal static bool ReadsClause(string text, CardEntity? card) =>
        text == Printed && card is { Faces.Count: 0 } && LineText.HasOneFace(card) && LineText.IsA(card, "Creature");

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "Saproling +2/+2", Self: null, Rest: null } ? Printed : null;

    private static string Printed { get; } =
        SliceInfo.Sentence(AffectedGroupFamily.PrintDeclarationGroup(Recipients)!) + " get +2/+2" + Suffix;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : Seq.Of<AbilityDef>(Bonus);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability == Bonus ? AbilitySourceCall.Needing(
            "WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(\n"
            + "            (ObjectFilter.Is(CardSubtype.Saproling) & ObjectFilter.YouControl) & ObjectFilter.YouHaveTheCitysBlessing),\n"
            + "            new LayerPart.PtModify(PtFormula.Of(2, 2)))))",
            "Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.Targeting") : null;
}
