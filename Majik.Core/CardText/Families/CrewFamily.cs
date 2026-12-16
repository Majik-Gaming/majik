using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A line that is wholly "Crew [N]" (CR 702.122a) of a Vehicle with one face; reminder text is not rules text (CR 207.2).
/// The parameter is N. A trailing sentence ("Activate only once each turn."), a line in a section, a line that grants crew
/// and a card of two faces are not read: each would need another ability than this frame (CR 602.5b, 711.2). The frame is
/// the one a card built from its text binds (<see cref="CrewAndSaddle.Frame"/>): tap creatures with total power N or
/// greater, then an artifact creature until end of turn. Saddle shares only the cost (CR 702.171a).
/// </summary>
public sealed partial class CrewFamily : WholeLineFamily, IAbilitySourceWriter
{
    [GeneratedRegex(@"^Crew (?<n>[1-9][0-9]{0,2})$")]
    private static partial Regex Printed();

    public CrewFamily() : base("crew", "CR 702.122a", "CR 301.7a", "CR 602.1")
    {
        Info = Info with { Item = "Majik-Gaming/majik#6450" };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Parameters(text, card) is { } n ? new LineReading(Name, n) : null;

    // The N of a line that is this family's, else null.
    private static string? Parameters(string text, CardEntity? card)
    {
        if (card is null || !text.StartsWith("Crew ", StringComparison.Ordinal)
            || Printed().Match(LineText.Bare(text)) is not { Success: true } m
            || !LineText.HasOneFace(card) || card.Faces.Count > 0 || !IsVehicle(card)
            || LineText.UnconditionalParagraph(card, text) is null)
            return null;
        return m.Groups["n"].Value;
    }

    /// <summary>Whether a printed line of <paramref name="card"/> is this family's: the card is a Vehicle that its own crew
    /// ability makes a creature, so it can attack and block (CR 301.7a, 702.122a).</summary>
    internal static bool Crews(CardEntity card) =>
        IsVehicle(card) && PrintedLines.Of(card).Any(line => Parameters(line.RecordText, card) is not null);

    private static bool IsVehicle(CardEntity card)
    {
        var dash = card.TypeLine.IndexOf('—', StringComparison.Ordinal);
        return dash >= 0 && card.TypeLine[dash..].Contains("Vehicle", StringComparison.Ordinal);
    }

    private static int? Power(string parameters) =>
        int.TryParse(parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
            && n.ToString(CultureInfo.InvariantCulture) == parameters
            ? n
            : null;

    protected override string? PrintLine(LineReading reading) => Power(reading.Parameters) is { } n ? $"Crew {n}" : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Power(reading.Parameters) is { } n ? Seq.Of<AbilityDef>(CrewAndSaddle.Frame(n)) : null;

    // The power of the exact frame: one crew cost, the result and no timing, targets or flavor word of its own.
    private static int? PowerOf(AbilityDef ability) =>
        ability is ActivatedAbilityDef { Costs: [CostDef.TapTotalPower { Crews: true } tap] } frame
            && frame == CrewAndSaddle.Frame(tap.Power)
            ? tap.Power
            : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => PowerOf(ability) is { } n ? $"Crew {n}" : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        PowerOf(ability) is { } n ? new AbilitySourceCall($"WithCrew({DefinitionLiterals.Number(n)})") : null;
}
