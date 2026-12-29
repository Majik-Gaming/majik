using Majik.Core.Abilities;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 702.138a. "Escape—{cost}, Exile N other cards from your graveyard.": the mana cost in braces and how many
/// other cards the cast exiles. The cast from the graveyard is offered from this record.</summary>
internal sealed record EscapeDef(string Cost, int Others) : FrameDef
{
    public const string KeywordName = "Escape";

    private static readonly string[] Numbers = ["two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    public string Cost { get; } = IsEscape(Cost, Others) ? Cost
        : throw new ArgumentException($"\"{Cost}\" with {Others} cards is not an escape cost.", nameof(Cost));

    /// <summary>The printed line of the cost, or null for a number of cards no line spells.</summary>
    internal static string? PrintedText(string cost, int others) => others is >= 2 and <= 10
        ? $"{KeywordName}—{cost}, Exile {Numbers[others - 2]} other cards from your graveyard." : null;

    internal static bool IsEscape(string? cost, int others) => cost is not null
        && CardData.PrintedCastCostParser.Escape(PrintedText(cost, others)) is { } read
        && read.ManaCost.ToBraceString() == cost && read.ExileCount == others;

    internal override void Materialize(FrameBuildContext context)
    {
        context.PrintedEscape(new CardData.EscapeDescriptor(ManaCost.Parse(Cost), Others));
        context.AddMarker(new KeywordAbility(KeywordName, context.Card, context.Owner) { Parameter = Cost });
    }
}
