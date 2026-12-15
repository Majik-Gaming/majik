using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// "Equipped creature gets +2/+1." as a whole line of a one-faced card: a static ability (CR 611.3a) that changes the
/// power and toughness of the creature the card is attached to in layer 7c (CR 613.4c). The words name the host, so no
/// subtype is asked of the card (CR 301.5f). The parameters are the changes as printed, a U+2212 minus sign read as
/// '-': "+2/+1", "+4/-1". A change that lowers power is not printed for Equipment and is not read.
/// </summary>
public sealed class EquippedCreatureGetsFamily : WholeLineFamily, IAbilitySourceWriter
{
    /// <summary>The partition of a change that adds to toughness, or leaves it.</summary>
    public const string Raises = "raises";

    /// <summary>The partition of a change that takes from toughness, so the equipped creature can die of it (CR 704.5f).</summary>
    public const string LowersToughness = "lowers toughness";

    private static readonly Regex Shape = new(
        @"^Equipped creature gets (\+\d+)/([+-]\d+)\.$", RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(@"^\+\d+/[+-]\d+$", RegexOptions.CultureInvariant);

    public EquippedCreatureGetsFamily() : base("equipped-creature-gets", "CR 301.5", "CR 611.3a", "CR 613.4c")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#5907",
            Partitions = [Raises, LowersToughness],
            Exclusions =
            [
                new ScenarioExclusion(Scenario.Replacement,
                    "CR 611.3a, 614.1: a static power and toughness change is not an event; no replacement effect applies to it"),
            ],
        };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card)
        && Shape.Match(LineText.Bare(text).Replace('−', '-')) is { Success: true } m
            ? new LineReading(Name, $"{m.Groups[1].Value}/{m.Groups[2].Value}")
            : null;

    protected override string? PrintLine(LineReading reading) =>
        Parameters.IsMatch(reading.Parameters) ? $"Equipped creature gets {reading.Parameters}." : null;

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (!Parameters.IsMatch(reading.Parameters)) return null;
        var change = reading.Parameters.Split('/');
        return Seq.Of<AbilityDef>(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,
            new LayerPart.PtModify(PtFormula.Of(Number(change[0]), Number(change[1]))))));

        static int Number(string printed) => int.Parse(printed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }

    // The change of "Equipped creature gets +a/+b." (CR 613.4c), the one static ability this family writes: two printed
    // numbers on the permanent the card is attached to. Any other static ability, a characteristic-defining one or one
    // with its own zones included, is not this family's.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is AbilityDef.Static fixedAbility && EquippedChange(fixedAbility) is { } change
            ? AbilitySourceCall.Needing("WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,\n            "
                + $"new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(change.Power)}, {DefinitionLiterals.Number(change.Toughness)})))))",
                "Majik.Core.Layers", "Majik.Core.Targeting")
            : null;

    private static (int Power, int Toughness)? EquippedChange(AbilityDef.Static ability)
    {
        if (ability.CharacteristicDefining || ability.FunctionsIn is not null) return null;
        if (ability.Effect.Parts is not [LayerPart.PtModify { Delta: { Power: { } power, Toughness: { } toughness } }]) return null;
        if (power is not Quantity.Constant p || toughness is not Quantity.Constant t) return null;
        return ability.Effect == ContinuousEffectDef.Of(Selector.AttachedTo, new LayerPart.PtModify(PtFormula.Of(p.Value, t.Value)))
            ? (p.Value, t.Value)
            : null;
    }
}
