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
public sealed class LandwalkWriterTests
{
    private static readonly LandwalkFamily Family = new();

    [Theory]
    [InlineData("Anaconda", "Swampwalk")]
    [InlineData("Canyon Wildcat", "Mountainwalk")]
    [InlineData("Emerald Oryx", "Forestwalk")]
    [InlineData("River Boa", "Islandwalk")]
    [InlineData("Righteous Avengers", "Plainswalk")]
    [InlineData("Desert Nomads", "Desertwalk")]
    public void ReadsRendersAndBuildsTheCanonicalMarker(string name, string marker)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(line => line.Text == marker);
        var reading = Family.Read(row, line.RecordText);
        reading.Should().Be(new LineReading("landwalk", marker.ToLowerInvariant()));
        Family.Uncite(Family.Cite(reading!), row).Should().Be(reading);
        Family.TryRender(reading!).Should().Be(marker);
        Family.Define(reading!)!.Value.Should().Equal(new AbilityDef.Keyword(marker));
        OracleLines.Classify(marker, isInstantOrSorcery: false).Single().Keyword.Should().Be(marker);
    }

    [Fact]
    public void TheGeneratorUsesTheSharedKeywordWriter()
    {
        var generated = Written(Pool("Anaconda"));
        DefinitionSource.Write(generated).Should().Contain(".WithKeyword(\"Swampwalk\");");
        using var game = new TestGame();
        var card = DefinitionBuild.Build(generated.Definition, game.Alice);
        card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(ability => ability.Keyword == "Swampwalk");
    }

    [Theory]
    [InlineData("Creature", "swampwalk")]
    [InlineData("Creature", "Swampwalk.")]
    [InlineData("Creature", "Swampwalk {1}")]
    [InlineData("Creature", "Landwalk")]
    [InlineData("Creature", "Snow swampwalk")]
    [InlineData("Creature", "Swampwalk, forestwalk")]
    [InlineData("Creature", "Flying, swampwalk")]
    [InlineData("Creature", "\"Swampwalk\"")]
    [InlineData("Creature", "This creature has swampwalk as long as you control a Swamp.")]
    [InlineData("Creature", "Create a token with swampwalk.")]
    [InlineData("Creature", "Level up {1}\nLEVEL 2-3\n2/2\nSwampwalk")]
    [InlineData("Creature", "Choose one —\n• Swampwalk")]
    [InlineData("Creature // Creature", "Swampwalk")]
    [InlineData("Artifact — Vehicle", "Swampwalk")]
    [InlineData("Land", "Swampwalk")]
    public void RefusesOtherWordingAndScopes(string type, string oracle)
    {
        var row = new CardEntity { Name = "Bearer", TypeLine = type, OracleText = oracle };
        PrintedLines.Of(row).Skip(1).Should().OnlyContain(line => Family.Read(row, line.RecordText) == null);
        Family.Read(row, "Swampwalk").Should().BeNull("a detached fragment does not establish a printed paragraph");
    }

    [Fact]
    public void ReadsAnUnconditionalVehicleKeywordBesideCrew()
    {
        var row = new CardEntity { Name = "Vehicle", TypeLine = "Artifact — Vehicle", OracleText = "Islandwalk (Reminder.)\nCrew 2" };
        Family.Read(row, "Islandwalk (Reminder.)").Should().Be(new LineReading("landwalk", "islandwalk"));
    }
}
