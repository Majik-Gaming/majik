using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

/// <summary>A permanent's controller keeps unspent mana of the printed color (CR 106.4, 500.5, 611.3a).</summary>
public sealed class RetainColoredManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "retain-colored-mana";
    private const string Red = "You don't lose unspent red mana as steps and phases end.";
    private static readonly LineReading Reading = new(FamilyName, "red");

    public RetainColoredManaFamily() : base(FamilyName, "CR 106.4", "CR 500.5", "CR 611.3a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349256113" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        text == Red && printed.Face is null && LineText.HasOneFace(card) && LineText.IsA(card, "Creature") ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Red : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(new StaticRetainManaDef(ManaColor.Red)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is StaticRetainManaDef { Color: ManaColor.Red }
            ? AbilitySourceCall.Needing("WithAbility(new StaticRetainManaDef(ManaColor.Red))", "Majik.Core.ValueObjects") : null;
}
