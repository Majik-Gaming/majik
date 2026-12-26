using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// "{T}: Add {R} or {W}. This land deals 1 damage to you." (CR 605, 120): a pain land or artifact. The parameters
/// are the two colours and the damage: "R or W;1". The line says "land" or "artifact" by the card's own kind
/// (<see cref="LineReading.Self"/>).
/// </summary>
public sealed class TapForManaAndDamageFamily() : WholeLineFamily("tap-for-mana-and-damage", "CR 605", "CR 120"), IAbilitySourceWriter
{
    private static readonly Regex Shape = new(
        @"^\{T\}: Add \{([WUBRG])\} or \{([WUBRG])\}\. This (land|artifact) deals 1 damage to you\.\z", RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(@"^([WUBRG]) or ([WUBRG]);1\z", RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Shape.Match(text) is { Success: true } m && m.Groups[1].Value != m.Groups[2].Value
            ? new LineReading(Name, $"{m.Groups[1].Value} or {m.Groups[2].Value};1", m.Groups[3].Value)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        Parameters.Match(reading.Parameters) is { Success: true } m && m.Groups[1].Value != m.Groups[2].Value
            && reading.Self is "land" or "artifact"
            ? $"{{T}}: Add {{{m.Groups[1].Value}}} or {{{m.Groups[2].Value}}}. This {reading.Self} deals 1 damage to you."
            : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null : LineText.IsA(card, "Land") ? "land" : "artifact";

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Rest is not null || TryRender(reading) is null) return null;
        var colors = reading.Parameters[..^";1".Length].Split(" or ");
        return Seq.Of<AbilityDef>(new TapManaDef(Seq.Of(LineText.Symbols(colors[0]), LineText.Symbols(colors[1])),
            DamageToController: 1));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Price: null, DamageToController: 1, HoldsSource: false } tap || tap.Outputs.Count != 2) return null;
        var first = LineText.Letters(tap.Outputs[0]);
        var second = LineText.Letters(tap.Outputs[1]);
        // The printed type word only identifies the ability's own source.
        var reading = new LineReading(Name, $"{first} or {second};1", Self: "land");
        return Define(reading) is { } defined && tap.Equals(defined[0])
            ? new AbilitySourceCall(
                $"WithAbility(new TapManaDef(Seq.Of({DefinitionLiterals.Literal(tap.Outputs[0])}, "
                + $"{DefinitionLiterals.Literal(tap.Outputs[1])}), DamageToController: 1))")
            : null;
    }
}
