using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// "Target creature gets +3/+3 until end of turn." as the whole text of an instant or sorcery with one face (CR 611.2a,
/// 613.4c). The parameters are the changes as printed, as the card data prints them (a U+2212 minus sign is read as '-'):
/// "+3/+3", "-2/-2", "-5/-0". The definition is one pump of one target creature by those fixed numbers until end of turn
/// (#6423). X, a group, "up to" or several targets, and a second sentence are not read; a card that prints the line beside
/// another spell paragraph waits for their composition in printed order (#5393, #6436).
/// </summary>
public sealed class TargetCreatureGetsFamily()
    : WholeLineFamily("target-creature-gets", "CR 611.2a", "CR 613.4c"), IAbilitySourceWriter, ISpellParagraph
{
    internal override bool ReadsFuseSpellPair => true;

    private static readonly Regex Shape = new(
        @"^Target creature gets ([+-]\d+)/([+-]\d+) until end of turn\.$", RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(@"^([+-])(\d+)/([+-])(\d+)$", RegexOptions.CultureInvariant);

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not { } name) return ReadLine(text, card);
        return SplitCards.IsFuseSpellPair(card) && card.Faces.SingleOrDefault(face => face.Name == name) is { } half
            && ReadLine(printed.Text, LineText.IndividualFace(half)) is { } reading
            ? reading with { Rest = name } : null;
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
        && Shape.Match(LineText.Bare(text).Replace('−', '-')) is { Success: true } m
            ? new LineReading(Name, $"{m.Groups[1].Value}/{m.Groups[2].Value}")
            : null;

    protected override string? PrintLine(LineReading reading) => Parameters.IsMatch(reading.Parameters)
        ? $"{(reading.Rest is { } face ? face + ": " : "")}Target creature gets {reading.Parameters} until end of turn."
        : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        reading.Family == Name && reading.Self is null
        && Parameters.Match(reading.Parameters) is { Success: true } m
        && Change(m.Groups[1].Value, m.Groups[2].Value) is { } power
        && Change(m.Groups[3].Value, m.Groups[4].Value) is { } toughness
            ? SpellFor(power, toughness)
            : null;

    // The pump beside another paragraph: its target takes the next slot of the whole spell (CR 601.2c).
    EffectDef? ISpellParagraph.ReadIn(LineReading reading, CardEntity face, IGrammar session) =>
        DefineSpell(reading) is { Effect: EffectDef.ModifyPt pump }
            ? new EffectDef.ModifyPt(new Affected.Target(session.DeclareTarget(TargetSpec.CreaturePermanent)),
                pump.Power, pump.Toughness, pump.Duration)
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell.Effect is EffectDef.ModifyPt { Power: QuantityDef.Fixed power, Toughness: QuantityDef.Fixed toughness }
        && spell == SpellFor(power.Value, toughness.Value)
            ? AbilitySourceCall.Needing("Spell(static targets => targets.Target(TargetSpec.CreaturePermanent),\n"
                + $"            new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed({DefinitionLiterals.Number(power.Value)}), "
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(toughness.Value)}), DurationDef.UntilEndOfTurn))",
                "Majik.Core.Layers", "Majik.Core.Targeting")
            : null;

    // A printed "-0" is the number 0 in the definition; the reading keeps the sign for the line.
    private static int? Change(string sign, string digits) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        && digits == DefinitionLiterals.Number(amount)
            ? sign == "-" ? -amount : amount
            : null;

    private static SpellDef SpellFor(int power, int toughness) => new(Seq.Of(TargetSpec.CreaturePermanent),
        new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed(power), new QuantityDef.Fixed(toughness),
            DurationDef.UntilEndOfTurn));
}
