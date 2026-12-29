using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// The shock land's line (CR 305.7, 118.12): "As this land enters, you may pay 2 life. If you don't, it enters tapped."
/// The parameter is the life: "2".
/// </summary>
public sealed class PayLifeOrEntersTappedFamily() : WholeLineFamily("pay-life-or-enters-tapped", "CR 614.1c", "CR 118.12"), IAbilitySourceWriter
{
    private const int Price = 2;
    public const string Line = "As this land enters, you may pay 2 life. If you don't, it enters tapped.";

    protected override LineReading? ReadLine(string text, CardEntity? card) => text == Line ? new LineReading(Name, "2") : null;

    protected override string? PrintLine(LineReading reading) => reading.Parameters == "2" ? Line : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading is { Self: null, Rest: null } && TryRender(reading) is not null
            ? Seq.Of<AbilityDef>(new PayLifeOrEntersTappedDef(Price))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is PayLifeOrEntersTappedDef { Life: > 0 } frame
            ? new AbilitySourceCall($"WithAbility(new PayLifeOrEntersTappedDef({DefinitionLiterals.Number(frame.Life)}))")
            : null;
}
