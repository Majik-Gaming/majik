using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "Unit tests of the Renown reader and the numbered-keyword writer")]
public sealed class RenownWriterTests
{
    private readonly RenownFamily _family = new();

    [Theory]
    [InlineData("Attacking creatures you control have first strike and renown 1.")]
    [InlineData("If it's renowned, untap it.")]
    [InlineData("Whenever this creature deals combat damage to a player, put a +1/+1 counter on it.")]
    [InlineData("Renown 2. Draw a card.")]
    [InlineData("Renown 2, flying")]
    [InlineData("Renown X")]
    [InlineData("Renown (Reminder text)")]
    [InlineData("Renown (Reminder text)12")]
    [InlineData("Renown 2147483648")]
    [InlineData("Renown 0")]
    [InlineData("Renown 02")]
    [InlineData("Renown +2")]
    public void RejectsOtherLines(string text) =>
        _family.Read(Row("Fixture", text: text), text).Should().BeNull();

    [Theory]
    [InlineData("family:renown(0)")]
    [InlineData("family:renown(02)")]
    [InlineData("family:renown(2;3)")]
    [InlineData("family:renown(2147483648)")]
    public void RejectsMalformedCitations(string citation) => _family.Uncite(citation).Should().BeNull();

    [Theory]
    [InlineData("Artifact")]
    [InlineData("Sorcery")]
    [InlineData("Creature — Bird // Creature — Fish")]
    public void RejectsNoncreaturesAndMultipleFaces(string typeLine) =>
        _family.Read(Row("Fixture", typeLine: typeLine, text: "Renown 2"), "Renown 2").Should().BeNull();

    [Fact]
    public void RejectsALevelBandKeyword()
    {
        var card = Row("Fixture", text: "Level up {1}\nLEVEL 2-3\n3/3\nRenown 2", layout: "leveler");
        _family.Read(card, "Renown 2").Should().BeNull();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    public void WritesTheNumberedKeyword(int value)
    {
        var bare = FormattableString.Invariant($"Renown {value}");
        var text = bare + " (Reminder text)";
        var card = Row("Fixture", text: text);
        var reading = _family.Read(card, text);
        reading.Should().NotBeNull();
        var uncited = _family.Uncite(_family.Cite(reading!), card);
        uncited.Should().Be(reading);
        _family.TryRender(uncited!).Should().Be(bare);
        _family.Define(reading!)!.Value.OfType<AbilityDef.Keyword>().Should()
            .ContainSingle(k => k.Name == "Renown" && k.Value == value);
        FileOf(card).Should().Contain(FormattableString.Invariant($".WithKeyword(\"Renown\", {value});"));
    }
}
