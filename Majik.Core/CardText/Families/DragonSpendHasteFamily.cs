using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A fixed red mana with a nontriggered haste rider for a Dragon creature spell (CR 106.6, 601.2i, 605.3, 702.10).
/// Any eligible cost may spend the mana. Only the committed matching spell receives the grant (CR 400.7a, 611.2).
/// </summary>
public sealed class DragonSpendHasteFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "dragon-spend-haste";
    internal const string Printed = "{T}: Add {R}. If that mana is spent on a Dragon creature spell, it gains haste until end of turn.";
    private const string Parameters = "R;Dragon";
    private static readonly TapManaDef Frame = new(Seq.Of("{R}"), Rider: new ManaRiderDef.HasteForCreatureSubtype(CardSubtype.Dragon));

    public DragonSpendHasteFamily() : base(FamilyName, "CR 106.6", "CR 400.7a", "CR 601.2i", "CR 605.3", "CR 611.2", "CR 702.10") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348773548", Form = ProofForm.Scenarios };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null ? ReadLine(text, null) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Printed ? new LineReading(Name, Parameters) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: Parameters, Self: null, Rest: null } && reading.Family == Name ? Printed : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => TryRender(reading) is not null ? Seq.Of<AbilityDef>(Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TapManaDef mana && mana == Frame
            ? AbilitySourceCall.Needing(
                "WithAbility(new TapManaDef(Seq.Of(\"{R}\"), Rider: new ManaRiderDef.HasteForCreatureSubtype(CardSubtype.Dragon)))",
                "Majik.Core.Cards.Types")
            : null;
}
