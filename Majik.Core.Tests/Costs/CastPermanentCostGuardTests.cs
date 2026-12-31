using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Costs;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>CR 601.2b, 601.2h. Check the costs the pool's readers actually build against the
/// actions in the cost clauses, independently of the payment interfaces. Discard and exile
/// from hand or graveyard must not put an ordinary cast behind a confirmation.</summary>
[Trait("Category", "Guard")]
public sealed class CastPermanentCostGuardTests(ITestOutputHelper output)
{
    [Fact]
    public void TheCostsReadFromEveryFace_ReportWhatCanHappenToAPermanent()
    {
        var pool = new EmbeddedCardRepository().Search(null, implementedOnly: false, int.MaxValue);
        var cards = new HashSet<string>(StringComparer.Ordinal);
        var byWay = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var wrong = new List<string>();
        foreach (var card in pool)
        {
            if (card.Faces.Count == 0) Read(card, card.OracleText);
            else foreach (var face in card.Faces) Read(card, face.OracleText);
        }

        var admitted = pool.Count(c => cards.Contains(c.Name) && c.IsImplemented);
        output.WriteLine($"{pool.Count} cards, {cards.Count} with a cost that can take a permanent, {admitted} playable");
        foreach (var (way, found) in byWay) output.WriteLine($"{way}: {found.Count}");
        cards.Should().Contain(["Deadly Dispute", "Fireblast", "Daze", "Lava Dart", "Battle Screech"]);
        wrong.Should().BeEmpty();

        void Read(CardEntity card, string? text)
        {
            if (AdditionalCostSentence.Find(text) is { } clause && AdditionalCostSentence.Parse(clause, null) is { } additional)
                Check(card, "additional", clause, additional);
            if (AdditionalCostSentence.FindGraveyardCast(text) is { } graveyard)
                Check(card, "graveyard", graveyard, AdditionalCostSentence.Parse(graveyard, null)!);
            if (PrintedAlternativeCostParser.TryParse(text) is { } spec)
                Check(card, "alternative", spec.Words, [PrintedAlternativeCost.For(spec)]);
            if (FlashbackOracleParser.TryParse(text) is { UnsupportedCost: null } flashback)
                Check(card, "flashback", flashback.RawCostText, flashback.Parts.Select(p => p.AsAdditionalCost()));
        }

        void Check(CardEntity card, string way, string words, IEnumerable<ICastCost> costs)
        {
            var expected = Regex.IsMatch(words, @"\b(sacrifice|return|tap|blight|forage|put a -1/-1 counter on|exile [^,]* you control)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var spends = costs.Any(c => c.SpendsOtherPermanent(card));
            if (spends != expected) wrong.Add($"{card.Name} ({way}): {words}");
            if (!spends) return;
            cards.Add(card.Name);
            if (!byWay.TryGetValue(way, out var found)) byWay[way] = found = new(StringComparer.Ordinal);
            found.Add(card.Name);
        }
    }
}
