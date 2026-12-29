using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of a whole-line reader and its definition output")]
public sealed class ConvokeKeywordWriterTests
{
    private static readonly ConvokeKeywordFamily Family = new();

    [Fact]
    public void LedevGuardian_RoundTripsThroughTheSharedKeywordWriterAndBuildsTheMarker()
    {
        var generated = Written(Pool("Ledev Guardian"));
        var reading = generated.Lines.Should().ContainSingle().Subject.Reading;
        reading.Should().Be(new LineReading("convoke", "convoke"));
        Family.Uncite(Family.Cite(reading), Pool("Ledev Guardian")).Should().Be(reading);
        Family.TryRender(reading).Should().Be("Convoke");
        generated.Definition.Faces[0].Abilities.Should().Equal(new AbilityDef.Keyword("Convoke"));
        DefinitionSource.Write(generated).Should().Contain(".WithKeyword(\"Convoke\");");

        using var game = new TestGame();
        var card = DefinitionBuild.Build(generated.Definition, game.Alice);
        card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(ability => ability.Keyword == "Convoke");
    }

    [Fact]
    public void EveryPoolOccurrenceIsReadOnlyWhenTheWholeLineIsASpellPayment()
    {
        string[] spellPayments = ["Convoke", "Delve", "Improvise", "Assist"];
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var occurrences = pool.SelectMany(card => PrintedLines.Of(card).Skip(1).Select(line =>
                (Card: card, Line: line, Words: line.Text.Split([", ", "; "], StringSplitOptions.None))))
            .Where(entry => entry.Words.Intersect(spellPayments, StringComparer.OrdinalIgnoreCase).Any()).ToList();

        occurrences.Should().NotBeEmpty();
        foreach (var (card, line, words) in occurrences)
        {
            var reading = Family.Read(card, line.RecordText);
            if (words.All(word => spellPayments.Contains(word, StringComparer.OrdinalIgnoreCase))
                && line.Section.Kind == SectionKind.None && LineText.HasOneFace(card)
                && card.Faces.Count <= 1 && !LineText.IsA(card, "Land"))
                reading.Should().Be(new LineReading("convoke", string.Join(';', words).ToLowerInvariant()),
                    $"{card.Name} prints a complete spell payment line");
            else
                reading.Should().BeNull($"{card.Name} prints a payment keyword in another reading or context");
        }
    }

    [Theory]
    [InlineData("Delve, improvise", "Delve", "Improvise")]
    [InlineData("Assist, convoke", "Assist", "Convoke")]
    public void ReadsAndWritesTheWholeList(string line, string first, string second)
    {
        var row = new CardEntity { Name = "Two payment keywords", TypeLine = "Creature", OracleText = line };
        var reading = Family.Read(row, line);
        reading.Should().NotBeNull();
        Family.TryRender(reading!).Should().Be(line);
        Family.Define(reading!)!.Value.Should().Equal(new AbilityDef.Keyword(first), new AbilityDef.Keyword(second));
    }

    [Theory]
    [InlineData("Creature", "convoke")]
    [InlineData("Creature", "Convoke.")]
    [InlineData("Creature", "Convoke {1}")]
    [InlineData("Creature", "Convoke, convoke")]
    [InlineData("Creature", "Flash; convoke")]
    [InlineData("Creature", "\"Convoke\"")]
    [InlineData("Creature", "Artifact spells you cast have convoke.")]
    [InlineData("Creature", "When this spell is convoked, draw a card.")]
    [InlineData("Creature", "Convoke target creature")]
    [InlineData("Land Creature", "Convoke")]
    [InlineData("Creature // Creature", "Convoke")]
    [InlineData("Plane", "Convoke")]
    public void RefusesTextOutsideTheStandaloneSpellReading(string type, string text) =>
        Family.Read(new CardEntity { Name = "Bearer", TypeLine = type, OracleText = text }, text).Should().BeNull();

    [Fact]
    public void RefusesAKeywordPrintedOnlyInASection()
    {
        var card = new CardEntity
        {
            Name = "Leveler", TypeLine = "Creature", OracleText = "Level up {1}\nLEVEL 2-3\n2/2\nConvoke",
        };
        var line = PrintedLines.Of(card).Single(line => line.Text == "Convoke");
        line.Section.Kind.Should().NotBe(SectionKind.None);
        Family.Read(card, line.RecordText).Should().BeNull();
    }
}
