using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #5786 - the classified lines of a permanent are cut where <see cref="LineSplitter.Lines"/> cuts them: a mode bullet is
/// part of the ability that offers it (CR 700.2), not a static ability of its own. An instant's or sorcery's paragraphs stay
/// one line each.
/// </summary>
[Trait("Category", "Guard")]
public sealed class OracleLinesTests
{
    private static CardEntity Card(string name) =>
        EmbeddedCardRepository.Shared.GetByName(name) ?? throw new InvalidOperationException(name + " is not in the pool");

    [Fact]
    public void AModalTrigger_IsOneTriggeredLine_WithItsModes()
    {
        var lines = OracleLines.Classify(Card("Territorial Kavu").OracleText, isInstantOrSorcery: false);

        lines.Select(l => (l.Number, l.Kind)).Should().Equal((1, LineKind.Static), (2, LineKind.Triggered));
        lines[1].Text.Should().StartWith("Whenever this creature attacks, choose one — • Discard a card.")
            .And.Contain("• Exile up to one target card from a graveyard.");
    }

    [Fact]
    public void AModalActivatedAbility_IsOneActivatedLine_WithTheCostOfItsHeader()
    {
        var lines = OracleLines.Classify(Card("Umezawa's Jitte").OracleText, isInstantOrSorcery: false);

        lines.Select(l => (l.Number, l.Kind)).Should().Equal((1, LineKind.Triggered), (2, LineKind.Activated), (3, LineKind.Keyword));
        lines[1].Cost.Should().Be("Remove a charge counter from Umezawa's Jitte");
        lines[1].Text.Should().EndWith("• You gain 2 life.");
    }

    [Theory]
    [InlineData("", "Add an amount of mana of that color equal to the number of opponents you attacked this turn.", LineKind.Mana)]
    [InlineData("Battlefront — ", "Add an amount of mana of that color equal to the number of opponents you attacked this turn.", LineKind.Mana)]
    [InlineData("", "Target creature gains protection from that color until end of turn.", LineKind.Activated)]
    public void ChoosingAColorAloneDoesNotDecideWhetherAnActivationIsMana(string prefix, string effect, LineKind expected)
    {
        var line = Assert.Single(OracleLines.Classify(prefix + "{T}: Choose a color. " + effect, isInstantOrSorcery: false));
        line.Kind.Should().Be(expected);
        line.Cost.Should().Be("{T}");
    }

    [Fact] // Regression guard: a spell's modes are judged by the cast, a line each.
    public void AModalSpell_KeepsOneSpellTextLinePerParagraph()
    {
        var lines = OracleLines.Classify(Card("Boros Charm").OracleText, isInstantOrSorcery: true);

        lines.Should().HaveCount(4);
        lines.Should().OnlyContain(l => l.Kind == LineKind.SpellText);
        lines.Skip(1).Should().OnlyContain(l => l.Text.StartsWith("• "));
    }

    [Fact]
    public void EveryPermanentWithModeBullets_IsCutWhereTheCardRecordsCutIt()
    {
        var permanents = EmbeddedCardRepository.Shared.Search(q: null, implementedOnly: false, limit: int.MaxValue)
            .Where(c => c.OracleText?.Contains('•') == true && IsPermanent(c.TypeLine))
            .ToList();
        permanents.Should().HaveCountGreaterThan(200, "the pool prints mode bullets on many permanents");

        var differing = permanents
            .Where(c => !OracleLines.Classify(c.OracleText, false).Select(l => l.Text).Distinct()
                .SequenceEqual(LineSplitter.Lines(c.OracleText).Select(l => l.Text).Distinct()))
            .Select(c => c.Name);

        differing.Should().BeEmpty("the coverage check and the card records share one splitting rule (CR 700.2)");
    }

    private static bool IsPermanent(string typeLine)
    {
        var types = TypeLineParser.Parse(typeLine).Types;
        return !types.Contains(CardType.Instant) && !types.Contains(CardType.Sorcery);
    }
}
