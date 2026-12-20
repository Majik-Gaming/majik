using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("Category", "Guard")]
public sealed class SacrificedPowerDrawWriterTests
{
    private const string Text = "Sacrifice a creature: Draw cards equal to the sacrificed creature's power, then discard three cards.";

    [Theory]
    [InlineData("Station\n7+ | " + Text)]
    [InlineData("{2}, " + Text)]
    [InlineData(Text + " Activate only as a sorcery.")]
    [InlineData("Target creature has “" + Text + "”")]
    [InlineData("Sacrifice a creature: Draw cards equal to the sacrificed creature's power, then discard two cards.")]
    public void AChangedInstructionOrScopeDoesNotBind(string text)
    {
        var card = Record(text);
        PrintedLines.Of(card).Skip(1).Should().OnlyContain(line => SacrificedPowerDrawFamily.ReadFrame(card, line) == null);
    }

    [Fact]
    public void TheOrdinaryOccurrenceBindsBesideAnIdenticalQuotedLine()
    {
        var card = Record($"Target creature has “\n{Text}\n”\n{Text}");
        var family = new SacrificedPowerDrawFamily();
        var lines = PrintedLines.Of(card).Where(line => line.Text == Text).ToArray();
        lines.Should().HaveCount(2);
        family.Read(card, Text).Should().BeNull();
        SacrificedPowerDrawFamily.ReadFrame(card, lines[0]).Should().BeNull();
        SacrificedPowerDrawFamily.ReadFrame(card, lines[1]).Should().NotBeNull();
        var reading = family.Read(card, lines[1]);
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(Text);
    }

    private static CardEntity Record(string text) => new() { Name = "Fixture", TypeLine = "Enchantment", OracleText = text };
}
