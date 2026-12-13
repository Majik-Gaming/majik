using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

[Trait("Category", "Guard")]
public sealed class MonarchInventoryTests
{
    [Fact]
    public void EveryMonarchLineHasAnIdentifiedUseAndUnprovedLinesKeepTheCardRefused()
    {
        var inventory = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .SelectMany(card => PrintedLines.Of(card)
                .Where(line => line.Number != 0 && Regex.IsMatch(line.Text, @"\bmonarch\b", RegexOptions.IgnoreCase))
                .Select(line => (card.Name, Line: line)))
            .ToArray();
        Assert.Contains(inventory, entry => entry.Line.Face == "Starscream, Seeker Leader");

        foreach (var (name, line) in inventory)
        {
            Assert.True(UseOf(line.Text) is not null, $"{name}, line {line.Number}: {line.Text}");
            if (CardRecords.All.TryGetValue(name, out var record)
                && record.Lines.Any(proof => proof.Line == line.Number && proof.IsProved && proof.Text == line.RecordText))
                continue;

            Assert.False(CardImplementation.IsPlayable(name, out _), $"{name}, line {line.Number}: {line.Text}");
        }
    }

    private static string? UseOf(string text) => text.ToLowerInvariant() switch
    {
        var line when line.Contains("until an opponent becomes the monarch") => "duration ending on acquisition",
        var line when line.Contains("the monarch as the turn began") => "turn-begin holder",
        var line when line.Contains("no monarch") => "no holder",
        var line when line.Contains("can't become the monarch") => "acquisition restriction",
        var line when Regex.IsMatch(line, @"^whenever (you become|an opponent becomes) the monarch") => "acquisition trigger",
        var line when line.Contains("becomes the monarch") || line.Contains("become the monarch") => "acquisition",
        var line when line.Contains("the monarch's end step") => "holder's turn event",
        var line when Regex.IsMatch(line, @"^(when|whenever|at) [^,.]+, if [^,.]+\bmonarch\b") => "intervening if",
        var line when line.Contains("if you're the monarch") || line.Contains("if you're not the monarch")
            || line.Contains("if an opponent is the monarch") || line.Contains("if that player is the monarch") =>
            "resolution or cost condition",
        var line when line.Contains("while you're the monarch") || line.Contains("as long as you're the monarch")
            || line.Contains("unless that player is the monarch") || line.Contains("unless defending player is the monarch")
            || line.Contains("the monarch controls") || line.Contains("attacks the monarch") =>
            "live holder",
        _ => null,
    };
}
