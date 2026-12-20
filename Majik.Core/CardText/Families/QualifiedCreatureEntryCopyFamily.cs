using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>The ordinary entry-copy paragraph for a creature you control with a minimum power,
/// with Dragon and flying as copiable exceptions (CR 614.12, 707.5, 707.9).</summary>
public sealed class QualifiedCreatureEntryCopyFamily()
    : WholeLineFamily(FamilyName, "CR 614.12", "CR 707.5", "CR 707.9"), IAbilitySourceWriter
{
    public const string FamilyName = "qualified-creature-entry-copy";

    private const string Prefix = "You may have this creature enter as a copy of a creature you control with power ";
    private const string Suffix = " or greater, except it's a Dragon in addition to its other types and it has flying.";
    private const string Flying = "Flying";

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null ? ReadLine(text, card) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Suffix, StringComparison.Ordinal))
            return null;
        if (card is not null && (LineText.FaceEntity(card, null) is not { } face || !LineText.IsA(face, "Creature")))
            return null;

        var origin = SelfOf(card);
        if (EntersAsCopyBinder.Read(text, origin) is not
            { Line.Sources.MinimumPower: { } power, Unread.Count: 0 }) return null;
        var reading = new LineReading(Name, DefinitionLiterals.Number(power), origin);
        return PrintLine(reading) == text ? reading : null;
    }

    protected override string SelfOf(CardEntity? card) => card?.Name ?? OwnName;

    protected override string? PrintLine(LineReading reading) =>
        Power(reading) is not null ? Prefix + reading.Parameters + Suffix : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Power(reading) is { } power && reading.Self is { } origin
            ? Seq.Of<AbilityDef>(new QualifiedCreatureEntryCopyDef(origin, power, CardSubtype.Dragon, new AbilityDef.Keyword(Flying)))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is QualifiedCreatureEntryCopyDef { AddedSubtype: CardSubtype.Dragon, AddedKeyword: { Name: Flying, Value: null } } frame
            && frame.Origin == cardName && frame.MinimumPower >= 0
            ? AbilitySourceCall.Needing(
                $"WithAbility(new QualifiedCreatureEntryCopyDef(CardName, {DefinitionLiterals.Number(frame.MinimumPower)}, "
                + $"CardSubtype.Dragon, new AbilityDef.Keyword({DefinitionLiterals.Literal(Flying)})))",
                "Majik.Core.Cards.Types", "Majik.Core.Layers")
            : null;

    private static int? Power(LineReading reading) =>
        reading is { Family: FamilyName, Rest: null }
        && int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var power)
        && reading.Parameters == DefinitionLiterals.Number(power) ? power : null;
}
