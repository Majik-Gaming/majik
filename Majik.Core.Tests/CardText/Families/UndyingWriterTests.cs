using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "Unit tests of the Undying reader and the shared valueless keyword writer")]
public sealed class UndyingWriterTests
{
    private readonly UndyingFamily _family = new();

    [Theory]
    [InlineData("Undying Vengeance")]
    [InlineData("Persist")]
    [InlineData("Undying 1")]
    [InlineData("Undying, flying")]
    [InlineData("Other creatures you control have undying.")]
    [InlineData("Target creature gains undying until end of turn.")]
    public void RejectsOtherWordings(string text) =>
        _family.Read(Row("Fixture", text: text), text).Should().BeNull();

    [Theory]
    [InlineData("Artifact")]
    [InlineData("Creature — Bird // Creature — Fish")]
    public void RejectsNoncreaturesAndMultipleFaces(string types) =>
        _family.Read(Row("Fixture", typeLine: types, text: "Undying"), "Undying").Should().BeNull();

    [Fact]
    public void RejectsALevelBandKeyword()
    {
        var row = Row("Fixture", text: "Level up {1}\nLEVEL 2-3\n3/3\nUndying", layout: "leveler");
        _family.Read(row, "Undying").Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("that")]
    [InlineData("this;this")]
    public void RejectsUnknownParameters(string parameters)
    {
        _family.Uncite($"family:undying({parameters})").Should().BeNull();
        _family.Define(new LineReading("undying", parameters)).Should().BeNull();
    }

    [Fact]
    public void WritesAValuelessKeywordFromItsReading()
    {
        const string text = "Undying (Reminder text)";
        var row = Row("Fixture", text: text);
        var reading = _family.Read(row, text);
        reading.Should().Be(new LineReading("undying", "this"));
        _family.Cite(reading!).Should().Be("family:undying(this)");
        _family.Uncite(_family.Cite(reading!), row).Should().Be(reading);
        _family.TryRender(reading!).Should().Be("Undying");
        _family.Define(reading!)!.Value.Should().ContainSingle().Which.Should().Be(new AbilityDef.Keyword("Undying"));
        var source = FileOf(row);
        source.Should().Contain(".WithKeyword(\"Undying\");");
        FileOf(row).Should().Be(source);
    }
}
