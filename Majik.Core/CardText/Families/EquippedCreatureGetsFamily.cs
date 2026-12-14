using System.Text.RegularExpressions;
using Majik.Core.CardData;

namespace Majik.Core.CardText;

/// <summary>
/// "Equipped creature gets +2/+1." as a whole line of a one-faced card: a static ability (CR 611.3a) that changes the
/// power and toughness of the creature the card is attached to in layer 7c (CR 613.4c). The words name the host, so no
/// subtype is asked of the card (CR 301.5f). The parameters are the changes as printed: "+2/+1". A change that lowers
/// power or toughness is not read yet (majik#5915).
/// </summary>
public sealed class EquippedCreatureGetsFamily : WholeLineFamily
{
    private static readonly Regex Shape = new(
        @"^Equipped creature gets (\+\d+)/(\+\d+)\.$", RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(@"^\+\d+/\+\d+$", RegexOptions.CultureInvariant);

    public EquippedCreatureGetsFamily() : base("equipped-creature-gets", "CR 301.5", "CR 611.3a", "CR 613.4c")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#5907",
            Exclusions =
            [
                new ScenarioExclusion(Scenario.Replacement,
                    "CR 611.3a, 614.1: a static power and toughness change is not an event; no replacement effect applies to it"),
            ],
        };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && Shape.Match(LineText.Bare(text)) is { Success: true } m
            ? new LineReading(Name, $"{m.Groups[1].Value}/{m.Groups[2].Value}")
            : null;

    protected override string? PrintLine(LineReading reading) =>
        Parameters.IsMatch(reading.Parameters) ? $"Equipped creature gets {reading.Parameters}." : null;
}
