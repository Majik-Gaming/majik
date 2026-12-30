using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// "{T}: Add [mana]. This land deals N damage to you." (CR 605.1a, 120.3): a pain land or artifact, Ancient Tomb. The
/// mana is any fixed output <see cref="FixedManaOutputRow"/> prints and N is one to three. The parameters are the mana
/// as the citation names it and the damage: "R or W;1", "CC;2", "any color;3". The line says "land", "artifact" or
/// "creature" by the card's own kind (<see cref="LineReading.Self"/>).
/// </summary>
public sealed class TapForManaAndDamageFamily() : WholeLineFamily("tap-for-mana-and-damage", "CR 605", "CR 120"), IAbilitySourceWriter
{
    private static readonly Regex Shape = new(
        @"^\{T\}: Add (?:" + FixedManaOutputRow.Shape + @")\. This (?<self>land|artifact|creature) deals (?<n>[1-3]) damage to you\.\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(@"^(?<output>[^;]+);(?<n>[1-3])\z", RegexOptions.CultureInvariant);

    protected override IReadOnlyList<string> RequiredWords { get; } = [" damage to you."];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Shape.Match(text) is { Success: true } m && FixedManaOutputRow.From(m) is { } output
            ? new LineReading(Name, $"{output};{m.Groups["n"].Value}", m.Groups["self"].Value)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        Parameters.Match(reading.Parameters) is { Success: true } m && reading.Self is "land" or "artifact" or "creature"
            && FixedManaOutputRow.Print(m.Groups["output"].Value) is { } output
            ? $"{{T}}: Add {output}. This {reading.Self} deals {m.Groups["n"].Value} damage to you."
            : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null
        : LineText.IsA(card, "Land") ? "land" : LineText.IsA(card, "Creature") ? "creature" : "artifact";

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Rest is not null || TryRender(reading) is null) return null;
        var m = Parameters.Match(reading.Parameters);
        return Seq.Of<AbilityDef>(new TapManaDef(
            new Seq<string>(FixedManaOutputRow.Options(m.Groups["output"].Value).Select(LineText.Symbols)),
            DamageToController: int.Parse(m.Groups["n"].ValueSpan, CultureInfo.InvariantCulture)));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Price: null, DamageToController: > 0, HoldsSource: false } tap) return null;
        var output = FixedManaOutputRow.ParametersOf(tap.Outputs.Select(LineText.Letters).ToArray());
        // The printed type word only identifies the ability's own source.
        var reading = new LineReading(Name, string.Create(CultureInfo.InvariantCulture, $"{output};{tap.DamageToController}"), Self: "land");
        return Define(reading) is { } defined && tap.Equals(defined[0])
            ? new AbilitySourceCall(
                $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal))}), "
                + $"DamageToController: {DefinitionLiterals.Number(tap.DamageToController)}))")
            : null;
    }
}
