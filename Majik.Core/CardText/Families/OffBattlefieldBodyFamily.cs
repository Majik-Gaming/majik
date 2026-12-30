using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A fixed creature body the card has only outside the battlefield (CR 113.6c, 604.3).</summary>
public sealed class OffBattlefieldBodyFamily() : WholeLineFamily(FamilyName, "CR 113.6c", "CR 604.3"), IAbilitySourceWriter
{
    public const string FamilyName = "off-battlefield-body";
    private const string Start = "As long as ";
    private const string Boundary = " isn't on the battlefield, it's ";
    private const string End = " creature in addition to its other types.";
    protected override IReadOnlyList<string> RequiredWords { get; } = [Boundary, End];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || !text.StartsWith(Start, StringComparison.Ordinal)
            || !text.EndsWith(End, StringComparison.Ordinal)) return null;
        var at = text.IndexOf(Boundary, StringComparison.Ordinal);
        if (at <= Start.Length || at + Boundary.Length >= text.Length - End.Length
            || !SelfReference.IsWholeReference(text[Start.Length..at], card)) return null;
        var reading = new LineReading(Name, text[(at + Boundary.Length)..^End.Length]);
        return Body(reading) is not null ? reading : null;
    }

    private static OffBattlefieldCharacteristicsDef? Body(LineReading reading)
    {
        if (reading.Family != FamilyName || reading is not { Self: null, Rest: null }) return null;
        var pieces = reading.Parameters.Split(' ');
        if (pieces is not ["a", var size, var kind]
            || size.Split('/') is not [var p, var t]
            || !int.TryParse(p, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var power)
            || !int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var toughness)
            || GraveyardTargetPhrase.ReadCreatureSubtype(kind) is not { } subtype
            || reading.Parameters != Words(power, toughness, subtype)) return null;
        return new(Seq.Of(CardType.Creature), Seq.Of(subtype), power, toughness);
    }

    private static string Words(int power, int toughness, CardSubtype subtype) =>
        $"a {DefinitionLiterals.Number(power)}/{DefinitionLiterals.Number(toughness)} {SubtypeNames.Printed(subtype)}";

    protected override string? PrintLine(LineReading reading) =>
        Body(reading) is null ? null : Start + OwnName + Boundary + reading.Parameters + End;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Body(reading) is { } body ? Seq.Of<AbilityDef>(body) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is OffBattlefieldCharacteristicsDef { Types: [CardType.Creature], Subtypes: [var kind] } body
            ? Start + OwnName + Boundary + Words(body.Power, body.Toughness, kind) + End : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is OffBattlefieldCharacteristicsDef { Types: [CardType.Creature], Subtypes: [var kind] } body
            ? AbilitySourceCall.Needing(
                $"WithAbility(new OffBattlefieldCharacteristicsDef(Seq.Of(CardType.Creature), Seq.Of(CardSubtype.{kind}), "
                + $"{DefinitionLiterals.Number(body.Power)}, {DefinitionLiterals.Number(body.Toughness)}))",
                ["Majik.Core.Definitions", "Majik.Core.Cards.Types"])
            : null;
}
