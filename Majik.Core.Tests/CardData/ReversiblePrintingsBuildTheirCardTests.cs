using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #4469 — a reversible printing's pool row ("Island // Island", layout
/// <c>reversible_card</c>, no characteristics of its own) is not a card of its own:
/// it is the printing of the one card its faces name, and a game builds that card, in
/// every zone, by the route a deck card takes. Rule 707.2 (a copy is made from the
/// same print) and rule 400.7 (a new object in each zone) hold for it as for any card;
/// the guard also copies the game, as the bot's search does (#6031, leak 14). Over the
/// whole pool: the rows are found by their layout, never listed, so a printing the next
/// data refresh adds is covered without a line here.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ReversiblePrintingsBuildTheirCardTests(ITestOutputHelper output)
{
    private static readonly ZoneType[] Zones =
        [ZoneType.Hand, ZoneType.Library, ZoneType.Graveyard, ZoneType.Exile, ZoneType.Battlefield];

    private static readonly IReadOnlyList<CardEntity> Pool =
        EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);

    /// <summary>Every reversible printing of the pool and the ordinary row of its Oracle card (by Oracle id,
    /// read here, not from the seed's own link).</summary>
    private static IEnumerable<(CardEntity Printing, CardEntity Card)> Printings()
    {
        var ordinary = Pool.Where(row => row.Layout != "reversible_card" && row.OracleId is not null)
            .ToLookup(row => row.OracleId, StringComparer.Ordinal);
        foreach (var printing in Pool.Where(row => row.Layout == "reversible_card"))
            yield return (printing, ordinary[printing.OracleId].Single());
    }

    public static IEnumerable<object[]> PrintingNames() => Printings().Select(p => new object[] { p.Printing.Name });

    [Fact]
    public void ThePoolHoldsTheRowsThisGuardCovers()
    {
        var all = Printings().ToList();
        // 53 rows name one card twice and 3 name an Adventure Dragon's two faces and the Dragon again.
        all.Count(p => p.Printing.Name.Split(" // ") is [var a, var b] && a == b).Should().BeGreaterThan(50);
        all.Count(p => p.Printing.Name.Split(" // ").Length == 3).Should().Be(3);
        all.Should().OnlyContain(p => p.Printing.Name != p.Card.Name);
        // The seed's own link to the card is the one the build follows, and every row has it.
        all.Should().OnlyContain(p => p.Printing.FaceImportDiagnostic == null && ReferenceEquals(p.Printing.CanonicalRow, p.Card));
    }

    [Theory]
    [MemberData(nameof(PrintingNames))]
    public void AReversiblePrinting_IsBuiltAsItsCard_InEveryZone_AndCopiesWithTheGame(string printingName)
    {
        var (printing, card) = Printings().Single(p => p.Printing.Name == printingName);
        var failures = new List<string>();
        foreach (var zone in Zones)
        {
            using var game = new TestGame(carol: new());
            var built = game.Place(game.Alice, printing.Name, zone);
            var single = game.Place(game.Bob, card.Name, zone);
            Shape(built).Should().Be(Shape(single), $"{printing.Name} in {zone} is built as {card.Name}");
            built.Name.Should().Be(single.Name);
            try
            {
                using var copy = new GameCopy(game);
                var copied = copy.Of(built);
                Shape(copied).Should().Be(Shape(built), $"{printing.Name} in {zone} is copied with the game");
            }
            catch (Exception e)
            {
                failures.Add($"{printing.Name} in {zone}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            }
        }
        foreach (var failure in failures) output.WriteLine(failure);
        failures.Should().BeEmpty();
    }

    private static string Shape(Card c) => string.Join(" | ", c.Name, c.ManaCost, c.GetType().Name,
        string.Join(",", c.CardTypes.Select(t => t.ToString()).Order(StringComparer.Ordinal)),
        string.Join(",", c.Abilities.Select(a => a.GetType().Name).Order(StringComparer.Ordinal)),
        c.MdfcState is not null ? "two faces" : "one face");
}
