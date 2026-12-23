using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The reader, the definition and the writer of a Station line (CR 702.184a).</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class StationWriterTests
{
    private static readonly StationFamily Family = new();
    private readonly IAbilitySourceWriter _writer = Family;

    private const string Reminder = "Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 4+.)";

    private static LineReading? Read(string text, string line, string typeLine = "Artifact — Spacecraft") =>
        Family.Read(Row("Fixture Ship", typeLine, text: text, cost: "{2}", power: null, toughness: null), line);

    [Theory]
    [InlineData("Station")]
    [InlineData(Reminder)]
    public void ReadsTheLineAndRoundTripsIt(string line)
    {
        var reading = Read(line + "\n4+ | Flying", line);
        reading.Should().NotBeNull();
        Family.TryRender(reading!).Should().Be("Station");
        var ability = Family.Define(reading!)!.Value.Single();
        _writer.TryPrintAbility(ability).Should().Be("Station");
        _writer.TryWriteAbility(ability, "Fixture Ship")!.Value.Call.Should().Be("WithStation()");
    }

    [Theory]
    [InlineData("Station 2")]
    [InlineData("Station, flying")]
    [InlineData("Creatures you control have station.")]
    [InlineData("4+ | Flying")]
    public void RefusesEveryOtherLine(string line) => Read(line, line).Should().BeNull();

    [Fact]
    public void RefusesACardOfTwoFaces() => Read("Station", "Station", "Artifact // Land").Should().BeNull();

    [Fact]
    public void TheBuilderNamesTheSameAbility()
    {
        var built = CardDefinition.Artifact("Fixture Ship", "{2}").WithStation().Build();
        built.Faces[0].Abilities.Single().Should().Be(Family.Define(new LineReading(Family.Name, ""))!.Value.Single());
    }
}
