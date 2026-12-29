using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "Unit tests of the Undying reader and the shared valueless keyword writer")]
public sealed class UndyingWriterTests
{
    private readonly TriggeredKeywordFamily _family = new();

    [Theory]
    [InlineData("Undying Vengeance")]
    [InlineData("Undying 1")]
    [InlineData("Undying, flying")]
    [InlineData("Other creatures you control have undying.")]
    [InlineData("Target creature gains undying until end of turn.")]
    public void RejectsOtherWordings(string text) =>
        _family.Read(Row("Fixture", text: text), text).Should().BeNull();

    [Theory]
    [InlineData("Sorcery")]
    [InlineData("Creature — Bird // Creature — Fish")]
    public void RejectsNonpermanentsAndMultipleFaces(string types) =>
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
        _family.Uncite($"family:triggered-keyword({parameters})").Should().BeNull();
        _family.Define(new LineReading(TriggeredKeywordFamily.FamilyName, parameters)).Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void UnrelatedLinesAreRejectedWithoutAllocating(int count)
    {
        var row = Row("Fixture", text: "Flying");
        var printed = PrintedLines.Of(row).Single(item => item.Number == 1);
        var misses = 0;
        var action = () =>
        {
            misses = 0;
            for (var i = 0; i < count; i++)
                if (_family.Read(row, printed) is null) misses++;
        };

        AllocationMeasurement.MeasureBytes(action).AtMost(0);
        misses.Should().Be(count);
    }

    [Fact]
    public void WritesAValuelessKeywordFromItsReading()
    {
        const string text = "Undying (Reminder text)";
        var row = Row("Fixture", text: text);
        var reading = _family.Read(row, text);
        reading.Should().Be(new LineReading(TriggeredKeywordFamily.FamilyName, "Undying"));
        _family.Cite(reading!).Should().Be("family:triggered-keyword(Undying)");
        _family.Uncite(_family.Cite(reading!), row).Should().Be(reading);
        _family.TryRender(reading!).Should().Be("Undying");
        _family.Define(reading!)!.Value.Should().ContainSingle().Which.Should().Be(new AbilityDef.Keyword("Undying"));
        var source = FileOf(row);
        source.Should().Contain(".WithKeyword(\"Undying\");");
        FileOf(row).Should().Be(source);
    }
}
