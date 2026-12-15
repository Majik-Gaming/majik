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
public sealed class EquippedCreatureGetsFamily : WholeLineFamily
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
}
