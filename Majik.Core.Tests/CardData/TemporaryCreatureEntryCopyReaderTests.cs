using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class TemporaryCreatureEntryCopyReaderTests
{
    [Fact]
    public void ThePrintedMirrorLineHasACompleteReadingAndDefinition()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Cursed Mirror")!;
        var reading = EntersAsCopyBinder.Read(card.OracleText, card.Name);

        reading.Should().NotBeNull();
        reading!.Line.Should().NotBeNull();
        reading.Line!.UntilEndOfTurn.Should().BeTrue();
        reading.Line.Except.AddKeywords.Should().Equal("Haste");
        reading.Unread.Should().BeEmpty();

        var family = new TemporaryCreatureEntryCopyFamily();
        var printed = PrintedLines.Of(card).Single(line => line.Number == 2).RecordText;
        var line = family.Read(card, printed)!;
        family.TryRender(line).Should().Be(printed);
        family.Uncite(family.Cite(line), card).Should().Be(line);

        var generated = DefinitionGenerator.Generate(card);
        generated.Refusals.Should().BeEmpty();
        generated.Card!.Lines.Select(line => line.Line).Should().Equal(1, 2);
    }

    [Fact]
    public void WindowsLineEndingsKeepTheWholeCopyParagraph()
    {
        var oracle = "{T}: Add {R}.\r\n" + EntersAsCopyBinder.TemporaryCreatureCopyLine + "\r\n";
        EntersAsCopyBinder.Read(oracle, "Cursed Mirror")!.Line!.UntilEndOfTurn.Should().BeTrue();
    }

    [Theory]
    [InlineData("you may have", "you have")]
    [InlineData("any creature on the battlefield", "a creature you control")]
    [InlineData("any creature on the battlefield", "target creature")]
    [InlineData("until end of turn", "until your next turn")]
    [InlineData("has haste", "has flying")]
    [InlineData("haste.", "haste. Draw a card.")]
    public void ChangedTermsHaveNoTemporaryCopyReading(string term, string changed)
    {
        var line = EntersAsCopyBinder.TemporaryCreatureCopyLine.Replace(term, changed, StringComparison.Ordinal);
        var row = new CardEntity { Name = "Fixture Mirror", TypeLine = "Artifact", OracleText = line, Layout = "normal" };
        var family = new TemporaryCreatureEntryCopyFamily();

        family.Read(row, line).Should().BeNull();
        EntersAsCopyBinder.Read(line, row.Name)?.Line.Should().BeNull();
    }

    [Theory]
    [InlineData("Station\n8+ | Flying\n", "")]
    [InlineData("Equipped creature has “Flying\n", "\nTrample.”")]
    public void ScopedTextCannotBeDetachedAndCited(string prefix, string suffix)
    {
        var line = EntersAsCopyBinder.TemporaryCreatureCopyLine;
        var row = new CardEntity { Name = "Fixture Mirror", TypeLine = "Artifact", OracleText = prefix + line + suffix };
        var family = new TemporaryCreatureEntryCopyFamily();
        var reading = family.Read(new CardEntity { Name = row.Name, TypeLine = row.TypeLine, OracleText = line }, line)!;
        family.Read(row, line).Should().BeNull();
        family.Uncite(family.Cite(reading), row).Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheOwnedCopyBindsOnceBesideAnIdenticalQuotedLine(bool ownedFirst)
    {
        const string line = EntersAsCopyBinder.TemporaryCreatureCopyLine;
        var grant = $"Equipped creature has “Flying\n{line}\nVigilance.”";
        var row = new CardEntity
        {
            Name = "Fixture Mirror", TypeLine = "Artifact",
            OracleText = ownedFirst ? $"{line}\n{grant}" : $"{grant}\n{line}",
        };
        var occurrences = PrintedLines.Of(row).Where(printed => printed.Text == line).ToArray();
        var owned = occurrences.Single(LineText.IsUnconditional);
        var quoted = occurrences.Single(printed => !LineText.IsUnconditional(printed));
        var family = new TemporaryCreatureEntryCopyFamily();
        var reading = family.Read(row, owned);

        reading.Should().NotBeNull();
        var citation = family.Cite(reading!);
        family.Read(row, line).Should().BeNull();
        family.Uncite(citation, row).Should().BeNull();
        family.Uncite(citation, row, owned).Should().Be(reading);
        family.Read(row, quoted).Should().BeNull();
        family.Uncite(citation, row, quoted).Should().BeNull();

        using var game = new TestGame();
        var bus = game.Services.Replacements;
        EntersAsCopyBinder.Bind(new Artifact(row.Name, "{3}"), row, bus, game.Services.Effects).Should().BeTrue();
        bus.Registered<ZoneMoveIntent>().OfType<EntersAsCopyReplacement>().Should().ContainSingle();
    }

    [Fact]
    public void AFormerlyOwnedOccurrenceCannotSupplyACopyAfterItsTextMovesIntoAQuotation()
    {
        const string line = EntersAsCopyBinder.TemporaryCreatureCopyLine;
        var row = new CardEntity { Name = "Fixture Mirror", TypeLine = "Artifact", OracleText = line };
        var owned = PrintedLines.Of(row)[1];
        var family = new TemporaryCreatureEntryCopyFamily();
        var reading = family.Read(row, owned)!;
        row.OracleText = $"Equipped creature has “Flying\n{line}\nVigilance.”";

        family.Read(row, owned).Should().BeNull();
        family.Uncite(family.Cite(reading), row, owned).Should().BeNull();
        using var game = new TestGame();
        var bus = game.Services.Replacements;
        EntersAsCopyBinder.Bind(new Artifact(row.Name, "{3}"), row, bus, game.Services.Effects).Should().BeFalse();
        bus.Registered<ZoneMoveIntent>().OfType<EntersAsCopyReplacement>().Should().BeEmpty();
    }
}
