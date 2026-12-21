using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class MyriadGuardTests(ITestOutputHelper output)
{
    [Fact]
    public void PoolHasOneIntrinsicTriggerPerPrintedInstance()
    {
        var mentions = new Regex(@"\bmyriad\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var reminder = new Regex(@"\s*\([^()]*\)");
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var rows = pool.Where(card => mentions.IsMatch(card.OracleText ?? "")).ToList();
        var printed = 0;
        var bearers = 0;
        using var table = new TestGame();
        foreach (var card in rows)
        {
            var expected = reminder.Replace(card.OracleText!, "").Split('\n')
                .SelectMany(line => line.Split(','))
                .Count(piece => piece.Trim().Equals("Myriad", StringComparison.OrdinalIgnoreCase));
            var parsed = PrintedKeywordLines.Parse(card.OracleText).Count(k => k is { Name: "Myriad", Parameter: null });
            Assert.Equal(expected, parsed);
            if (expected == 0) continue;
            var bearer = (Permanent)table.Place(table.Alice, card.Name);
            Assert.Equal(expected, bearer.Abilities.OfType<TriggeredAbility>().Count(a => a.KeywordName == "Myriad"));
            printed += expected;
            bearers++;
        }

        Assert.True(bearers > 0);
        output.WriteLine($"{rows.Count} Oracle-text mentions, {bearers} printed bearers, {printed} printed instances");
    }
}
