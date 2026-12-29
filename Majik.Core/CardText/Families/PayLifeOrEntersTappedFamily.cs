using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// The shock land's line (CR 305.7, 118.12): "As this land enters, you may pay 2 life. If you don't, it enters tapped."
/// The parameter is the printed life payment.
/// </summary>
public sealed class PayLifeOrEntersTappedFamily() : WholeLineFamily("pay-life-or-enters-tapped", "CR 614.1c", "CR 118.12"), IAbilitySourceWriter
{
    private const string Start = "As this land enters, you may pay ";
    private const string Ending = " life. If you don't, it enters tapped.";
    public const string Line = Start + "2" + Ending;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text.StartsWith(Start, StringComparison.Ordinal) && text.EndsWith(Ending, StringComparison.Ordinal)
        && text.Length > Start.Length + Ending.Length
        && Price(text.AsSpan(Start.Length, text.Length - Start.Length - Ending.Length)) is { } life
            ? new LineReading(Name, DefinitionLiterals.Number(life)) : null;

    protected override string? PrintLine(LineReading reading) => Price(reading.Parameters) is { } life
        ? $"{Start}{DefinitionLiterals.Number(life)}{Ending}" : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading is { Self: null, Rest: null } && TryRender(reading) is not null && Price(reading.Parameters) is { } life
            ? Seq.Of<AbilityDef>(new PayLifeOrEntersTappedDef(life))
            : null;

    private static int? Price(ReadOnlySpan<char> text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var life) && life > 0 ? life : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is PayLifeOrEntersTappedDef { Life: > 0 } frame
            ? new AbilitySourceCall($"WithAbility(new PayLifeOrEntersTappedDef({DefinitionLiterals.Number(frame.Life)}))")
            : null;
}
