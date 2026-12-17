using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "Unit tests of the Unleash reader and the shared valueless keyword writer")]
public sealed class UnleashWriterTests
{
    private readonly UnleashFamily _family = new();

    [Theory]
    [InlineData("Unleash 1")]
    [InlineData("Unleash, flying")]
    [InlineData("Unleash (Reminder text), flying")]
    [InlineData("Flying, unleash")]
    [InlineData("Other Dogs you control have unleash.")]
    [InlineData("It gains “Unleash.”")]
    public void RejectsOtherWordings(string text) =>
        _family.Read(Row("Fixture", text: text), text).Should().BeNull();

    [Theory]
    [InlineData("Artifact", "Unleash", "normal")]
    [InlineData("Creature — Bird // Creature — Fish", "Unleash", "transform")]
    [InlineData("Creature — Bird", "Level up {1}\nLEVEL 2-3\n3/3\nUnleash", "leveler")]
    public void RejectsNoncreaturesMultipleFacesAndScopedLines(string types, string text, string layout) =>
        _family.Read(Row("Fixture", typeLine: types, text: text, layout: layout), "Unleash").Should().BeNull();

    [Theory]
    [InlineData("")]
    [InlineData("that")]
    [InlineData("this;this")]
    public void RejectsUnknownParameters(string parameters)
    {
        _family.Uncite($"family:unleash({parameters})").Should().BeNull();
        _family.Define(new LineReading("unleash", parameters)).Should().BeNull();
    }

    [Fact]
    public void WritesOneValuelessKeywordFromItsReading()
    {
        const string text = "Unleash (Reminder text)";
        var row = Row("Fixture", text: text);
        var reading = _family.Read(row, text);
        reading.Should().Be(new LineReading("unleash", "this"));
        _family.Cite(reading!).Should().Be("family:unleash(this)");
        _family.Uncite(_family.Cite(reading!), row).Should().Be(reading);
        _family.TryRender(reading!).Should().Be("Unleash");
        _family.Define(reading!)!.Value.Should().ContainSingle().Which.Should().Be(new AbilityDef.Keyword("Unleash"));
        FileOf(row).Should().Contain(".WithKeyword(\"Unleash\");");
    }
}
