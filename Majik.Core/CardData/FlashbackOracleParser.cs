using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData;

/// <summary>
/// CR 702.34 — finds the "Flashback—[cost]" or "Flashback {cost}" line in a card's text, for a card that has no
/// definition, and reads its cost with <see cref="CardText.FlashbackKeywordFamily"/>.
///
/// <para>Returns <c>null</c> when no flashback line is present. It does not bind the spell's effects.</para>
/// </summary>
public static class FlashbackOracleParser
{
    // The keyword starts a printed line. A grant in a spell's instruction and the keyword's reminder
    // text are outside the cost (CR 702.34a).
    private static readonly Regex FlashbackLine = new(
        @"^[ \t]*flashback[ \t]*(?:[—\-–]|[ \t])[ \t]*(?<cost>[^.(\n\r]+?)(?:[ \t]*[.(]|\r?$)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex ManaCostPattern = new(
        @"\{[^}]+\}", RegexOptions.Compiled);

    private static CardEntity Sorcery => new() { Name = "Flashback", TypeLine = "Sorcery", Layout = "normal" };

    public static FlashbackDescriptor? TryParse(string? oracleText)
    {
        if (string.IsNullOrWhiteSpace(oracleText)) return null;

        var match = FlashbackLine.Match(oracleText);
        if (!match.Success) return null;

        var costText = match.Groups["cost"].Value.Trim();
        if (costText.Length == 0) return null;

        // One grammar for every card: the keyword family reads the cost, and a part it has no row for is reported,
        // so a caller does not offer a flashback with a cost it would not charge.
        if (CardText.FlashbackKeywordFamily.ReadCosts(costText, Sorcery) is { } costs)
            return FlashbackDescriptor.Of(costs, costText);

        var symbols = string.Concat(ManaCostPattern.Matches(costText).Select(m => m.Value));
        return new FlashbackDescriptor(
            symbols.Length == 0 ? ManaCost.Zero : ManaCost.Parse(symbols), default, costText)
        {
            UnsupportedCost = costText,
        };
    }
}

/// <summary>
/// The cost of a "Flashback" line: its mana, and every other part as the shared cost record.
///
///   - <see cref="ManaCost"/>: the mana portion (<see cref="Majik.Core.ValueObjects.ManaCost.Zero"/> when the
///     flashback is purely non-mana, e.g. Lava Dart). This is the alternative cost (CR 118.9).
///   - <see cref="Parts"/>: the other parts, paid as additional costs of the cast (CR 601.2h).
///   - <see cref="RawCostText"/>: original text after the keyword, for diagnostics and the offer's label.
/// </summary>
public sealed record FlashbackDescriptor(ManaCost ManaCost, Seq<CostDef> Parts, string RawCostText)
{
    /// <summary>The cost text when the engine does not read every part of it, or null. A caller must not offer
    /// the flashback when this is set: it could not charge the whole cost.</summary>
    public string? UnsupportedCost { get; init; }

    internal static FlashbackDescriptor Of(Seq<CostDef> costs, string text)
    {
        var mana = costs[0] as CostDef.Mana;
        return new FlashbackDescriptor(
            mana is null ? ManaCost.Zero : ManaCost.Parse(mana.Cost),
            new Seq<CostDef>([.. costs.Skip(mana is null ? 0 : 1)]), text);
    }
}
