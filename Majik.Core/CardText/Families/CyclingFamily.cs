using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

/// <summary>
/// A line that is wholly "Cycling [cost]" (CR 702.29). The parameter is the cost: the mana as printed ("{1}{U}"), or
/// "pay 2 life". Typecycling, lists of keywords and other prices such as "Cycling—Sacrifice a land." are outside
/// the definition form.
/// </summary>
public sealed class CyclingFamily() : WholeLineFamily("cycling", "CR 702.29", "CR 207.2"), IAbilitySourceWriter
{
    private static readonly Regex ForMana = new(@"^Cycling ((?:\{[^{}]+\})+)$", RegexOptions.CultureInvariant);

    private static readonly Regex ForLife = new(@"^Cycling—Pay (\d+) life\.$", RegexOptions.CultureInvariant);

    private static readonly Regex Mana = new(@"^(?:\{[^{}]+\})+\z", RegexOptions.CultureInvariant);

    private static readonly Regex Life = new(@"^pay (0|[1-9][0-9]*) life\z", RegexOptions.CultureInvariant);
    private static readonly Regex GenericPip = new(@"\{[0-9]+\}", RegexOptions.CultureInvariant);

    // Ownership has already been checked by the calling family. Only compare the printed syntax here.
    internal static bool HasStandaloneSyntax(string bare) => ForMana.IsMatch(bare) || ForLife.IsMatch(bare);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var bare = LineText.Bare(text);
        if (ForMana.Match(bare) is { Success: true } mana) return new LineReading(Name, mana.Groups[1].Value);
        return ForLife.Match(bare) is { Success: true } life ? new LineReading(Name, $"pay {life.Groups[1].Value} life") : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Mana.IsMatch(reading.Parameters) ? $"Cycling {reading.Parameters}"
        : Life.Match(reading.Parameters) is { Success: true } m ? $"Cycling—Pay {m.Groups[1].Value} life."
        : null;

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Family != Name || reading.Self is not null || reading.Rest is not null) return null;
        var price = reading.Parameters;
        if (Life.Match(price) is { Success: true } life
            && int.TryParse(life.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
            return Seq.Of<AbilityDef>(new CyclingDef(new CostDef.Life(amount)));

        return ManaPrice(price) is { } mana ? Seq.Of<AbilityDef>(new CyclingDef(mana)) : null;
    }

    internal static CostDef.Mana? ManaPrice(string price)
    {
        // A single printed mana price has at most one generic symbol. The payment parser also accepts
        // legacy unbraced strings and would read adjacent numbers as one number.
        if (!Mana.IsMatch(price) || !ManaCostFamily.IsCost(price) || GenericPip.Count(price) > 1) return null;
        try
        {
            var parsed = ManaCost.Parse(price);
            if (parsed.Generic < parsed.Colorless + parsed.Snow || parsed.TotalValue < 0) return null;
            return new CostDef.Mana(price);
        }
        catch (Exception ex) when (ex is OverflowException or FormatException)
        {
            return null;
        }
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not CyclingDef { Quality.Count: 0 } cycling) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        return ActivationCostSource.Write(cycling.Price, cardName, namespaces) is { } price
            ? AbilitySourceCall.Needing($"WithAbility(new CyclingDef({price}))", [.. namespaces])
            : null;
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => ability switch
    {
        CyclingDef { Quality.Count: 0, Price: CostDef.Mana mana } => $"Cycling {mana.Cost}",
        CyclingDef { Price: CostDef.Life life } => $"Cycling—Pay {DefinitionLiterals.Number(life.Amount)} life.",
        _ => null,
    };
}
