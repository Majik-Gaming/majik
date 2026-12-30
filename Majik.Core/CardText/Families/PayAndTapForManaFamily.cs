using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// Fixed mana activations with a price in mana, life or energy, and "{T}: Add" lines whose mana is limited in what it
/// pays for (CR 106.6) or counted from the battlefield (CR 605.1a, 602.1). A separate tap, a self-sacrifice and a
/// once-each-turn limit are carried by the same mana frame. The older {1}, {T} citations and restricted Dragon mana keep
/// their printed forms.
/// </summary>
public sealed class PayAndTapForManaFamily() : WholeLineFamily("pay-and-tap-for-mana", "CR 605", "CR 106.1"), IAbilitySourceWriter
{
    /// <summary>The line of #4999: one mana of a colour chosen as the ability is activated.</summary>
    public const string AnyColorLine = "{1}, {T}: Add one mana of any color.";

    public const string AnyColor = FixedManaOutputRow.AnyColor;

    /// <summary>Two mana in any combination, spent on Dragon spells and abilities of Dragons.</summary>
    public const string DragonPairs = "1;" + AnyTwo + "Dragon";

    private const string AnyTwo = "any two colors;";

    private const string PairsHead = "{1}, {T}: Add two mana in any combination of colors. Spend this mana only to cast ";

    private static readonly Regex PairsShape = new(
        @"^" + Regex.Escape(PairsHead) + @"(?<type>[A-Z][a-z]+) spells or activate abilities of \k<type>s\.\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex LegacyMana = new(@"^(?:[WUBRGC]{1,3}|any color)\z", RegexOptions.CultureInvariant);

    protected override IReadOnlyList<string> RequiredWords { get; } = [FixedManaActivation.Add];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var paysResource = text.StartsWith("{T}, Pay ", StringComparison.Ordinal);
        var tapsOnly = text.StartsWith("{T}" + FixedManaActivation.Add, StringComparison.Ordinal);
        if (!text.StartsWith('{') || text.StartsWith("{T}", StringComparison.Ordinal) && !paysResource && !tapsOnly) return null;
        if (PairsShape.Match(text) is { Success: true } pairs && SubtypeOf(pairs.Groups["type"].Value) is { } subtype)
            return new LineReading(Name, "1;" + AnyTwo + subtype);
        if (FixedManaActivation.Read(text, card) is not { } read) return null;
        if (paysResource != read.MaterialCost is CostDef.Life or CostDef.Energy) return null;
        var price = read.Price ?? (paysResource ? text["{T}, ".Length..text.IndexOf(FixedManaActivation.Add, StringComparison.Ordinal)]
            : tapsOnly ? "" : null);
        if (price is null) return null;
        if (read is { Price: "{1}", Tap: true, Sacrifice: null, Once: false, Limit: null } && LegacyMana.IsMatch(read.Output))
            return new LineReading(Name, "1;" + read.Output);
        var limit = read.CreatureHaste ? ";creature-haste"
            : read.Limit is null ? "" : ";" + read.Limit.Replace(",", "%2C", StringComparison.Ordinal);
        var tap = read.Exert ? "exert" : read.Tap ? "tap" : "";
        return card is null || FixedManaActivation.IsPermanent(card)
            ? new LineReading(Name, $"{price};{read.Output};{tap};{(read.Once ? "once" : "")}{limit}", read.Sacrifice)
            : null;
    }

    internal static FixedManaActivation? ActivationOf(LineReading reading)
    {
        if (reading.Rest is not null) return null;
        var parts = reading.Parameters.Split(';');
        if (parts is ["1", var output] && LegacyMana.IsMatch(output) && reading.Self is null)
            return new FixedManaActivation(output, "{1}", true, null, false);
        if (parts is not ([_, _, "" or "tap" or "exert", "" or "once"] or [_, _, "" or "tap" or "exert", "" or "once", _])) return null;
        var resource = FixedManaActivation.ReadResource(parts[0]);
        if (resource is null && parts[0].Length > 0 && !FixedManaActivation.IsPrice(parts[0])) return null;
        var haste = parts is [_, _, _, _, "creature-haste"];
        return new FixedManaActivation(parts[1], resource is null && parts[0].Length > 0 ? parts[0] : null, parts[2] != "", reading.Self,
            parts[3] == "once", resource, parts.Length == 5 && !haste ? parts[4].Replace("%2C", ",", StringComparison.Ordinal) : null,
            Exert: parts[2] == "exert", CreatureHaste: haste);
    }

    private static CardSubtype? SubtypeOf(string name) =>
        Enum.TryParse<CardSubtype>(name, out var subtype) && subtype.ToString() == name
            && CreatureTypes.IsCreatureType(subtype) ? subtype : null;

    private static CardSubtype? PairsSubtype(string parameters) =>
        parameters.StartsWith("1;" + AnyTwo, StringComparison.Ordinal) ? SubtypeOf(parameters[("1;" + AnyTwo).Length..]) : null;

    protected override string? PrintLine(LineReading reading) =>
        PairsSubtype(reading.Parameters) is { } subtype ? $"{PairsHead}{subtype} spells or activate abilities of {subtype}s."
        : ActivationOf(reading)?.Print();

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (TryRender(reading) is null) return null;
        if (PairsSubtype(reading.Parameters) is { } subtype)
        {
            var filter = new CostSpellFilter.Subtype(subtype);
            return Seq.Of<AbilityDef>(new TapManaDef(
                new Seq<string>(TapForManaFamily.AnyTwoColors.Select(LineText.Symbols)), new CostDef.Mana("{1}"),
                SpendOnly: new SpendOnlyDef(filter, filter)));
        }

        return ActivationOf(reading) is { } activation ? Seq.Of<AbilityDef>(activation.Define()) : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { DamageToController: 0, HoldsSource: false } tap
            || tap.Price is null && tap.MaterialCost is not (null or CostDef.Life or CostDef.Energy)) return null;
        // A free line is this family's only when it limits or counts its mana: the others have their own.
        if (tap.Price is null && tap.MaterialCost is null
            && (tap.SacrificeSelf || tap.SpendOnly is null && tap.Counted is null)) return null;
        if (tap.Counted is { } counted)
        {
            var paid = tap.Price is null ? "" : $"new CostDef.Mana({DefinitionLiterals.Literal(tap.Price.Cost)}), ";
            return CountedManaOutput.Of(counted) is { } output
                && tap == new FixedManaActivation(output.Print(), tap.Price?.Cost, true, null, false).Define()
                ? output.Write(cardName, argument => $"WithAbility(new TapManaDef(default, {paid}{argument}))")
                : null;
        }
        if (tap.Price is { } price && tap.SpendOnly is { AbilitiesOf: CostSpellFilter.Subtype(var subtype), Words: null })
        {
            var written = $"new CostSpellFilter.Subtype(CardSubtype.{subtype})";
            return Define(new LineReading(Name, "1;" + AnyTwo + subtype)) is { } pairs && tap.Equals(pairs[0])
                ? AbilitySourceCall.Needing(
                    $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal))}), "
                    + $"new CostDef.Mana({DefinitionLiterals.Literal(price.Cost)}), "
                    + $"SpendOnly: new SpendOnlyDef({written}, {written})))",
                    "Majik.Core.Cards.Types")
                : null;
        }

        return FixedManaActivation.CanWrite(tap) ? new AbilitySourceCall(FixedManaActivation.Write(tap)) : null;
    }
}
