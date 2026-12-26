using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Tests.CardText;

[Trait("Category", "Guard")]
public sealed class RequiredWordsGuardTests
{
    private class FixtureFamily() : WholeLineFamily("required-words-fixture", "CR 702.9")
    {
        protected override LineReading? ReadLine(string text, CardEntity? card) => new(Name, text);

        protected override string? PrintLine(LineReading reading) => reading.Parameters;
    }

    private sealed class DeclaringFamily : FixtureFamily
    {
        protected override IReadOnlyList<string> RequiredWords { get; } = ["Fly", "ing"];
    }

    [Fact]
    public void AFamilyWithRequiredWordsReadsOnlyLinesContainingAllOfThem()
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature — Bird", OracleText = "Flying\nFly\ning" };
        var family = new DeclaringFamily();
        var lines = PrintedLines.Of(card);

        Assert.NotNull(family.Read(card, lines[1]));
        Assert.Null(family.Read(card, lines[2]));
        Assert.Null(family.Read(card, lines[3]));
        Assert.Null(family.Read(card, "Fly"));
        Assert.NotNull(family.Read(card, "Fl (reminder)ying"));
    }

    [Fact]
    public void AFamilyWithoutRequiredWordsStillReadsItsLines()
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature — Bird", OracleText = "Fly" };
        var family = new FixtureFamily();

        Assert.NotNull(family.Read(card, PrintedLines.Of(card)[1]));
        Assert.NotNull(family.Read(card, "Fly"));
    }

    [Fact]
    public void TheGuardRejectsADeclarationThatWouldHideAnAcceptedLine()
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature — Bird", OracleText = "Flying\nFly" };
        var family = new DeclaringFamily();

        var error = Assert.ThrowsAny<XunitException>(() => AssertDeclarations([card], [family]));

        Assert.Contains("required-words-fixture: Fixture: Fly", error.Message.Split('\n'));
    }

    [Fact]
    public void TheGuardAsksTheModesAndTheStationLinesOfACard()
    {
        var modal = new CardEntity { Name = "Modes", TypeLine = "Creature — Bird", OracleText = "Choose one —\n• Fly\n• Flying" };
        var station = new CardEntity { Name = "Station", TypeLine = "Artifact — Spacecraft", OracleText = "Station\n8+ | Fly" };

        var error = Assert.ThrowsAny<XunitException>(() => AssertDeclarations([modal, station], [new DeclaringFamily()]));

        Assert.Contains("required-words-fixture: Modes: Fly", error.Message.Split('\n'));
        Assert.Contains("required-words-fixture: Station: Fly", error.Message.Split('\n'));
    }

    [Fact]
    public void EveryPoolLineADeclaringFamilyReadsHasItsWords()
    {
        var declaring = DefinitionGenerator.Readers.Where(f => f.DeclaresRequiredWords).ToArray();
        Assert.NotEmpty(declaring);
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);

        AssertDeclarations(pool, declaring);
    }

    // The card, and each part of it that is read as a card of its own: a mode (OneLineSpell) and a line under a station symbol.
    private static IEnumerable<CardEntity> AsRead(CardEntity card)
    {
        yield return card;
        foreach (var mode in PrintedLines.Of(card).Where(line => line.IsModal).SelectMany(line => line.Parts.Skip(1)))
            yield return new CardEntity
            {
                Name = card.Name, ManaCost = card.ManaCost, TypeLine = card.TypeLine, Layout = "normal",
                OracleText = mode.Text.TrimStart('•', ' '),
            };
        if (StationSections.Of(card, out _) is { } sections)
            foreach (var line in sections.Lines) yield return sections.ReadingCardOf(card, line);
    }

    private static void AssertDeclarations(IEnumerable<CardEntity> cards, IReadOnlyList<WholeLineFamily> declaring)
    {
        var missing = new List<string>();
        var read = new HashSet<string>(StringComparer.Ordinal);
        foreach (var card in cards.SelectMany(AsRead))
        {
            using var cache = LineReadingCache.Enter();
            foreach (var line in PrintedLines.Of(card))
                foreach (var family in declaring)
                {
                    if (family.ReadIgnoringWords(card, line) is not { } original) continue;
                    read.Add(family.Name);
                    if (family.Read(card, line) != original) missing.Add($"{family.Name}: {card.Name}: {line.RecordText}");
                }
        }
        Assert.True(missing.Count == 0, "These accepted lines lack required words:\n" + string.Join("\n", missing.Take(20)));
        var unread = declaring.Where(f => !f.ReadsNoLineYet && !read.Contains(f.Name)).Select(f => f.Name).ToArray();
        Assert.True(unread.Length == 0, "These families declare required words and read no pool line: " + string.Join(", ", unread));
    }
}
