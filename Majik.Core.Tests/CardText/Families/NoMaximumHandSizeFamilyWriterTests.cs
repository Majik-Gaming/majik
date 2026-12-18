using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class NoMaximumHandSizeFamilyWriterTests
{
    private static readonly NoMaximumHandSizeFamily Family = new();

    [Theory]
    [InlineData("Reliquary Tower")]
    [InlineData("Thought Vessel")]
    [InlineData("Decanter of Endless Water")]
    public void TheGeneratorWritesTheFrame_ForEachCardThatPrintsTheLine(string name)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => Family.Read(row, l.RecordText) is not null);
        var reading = Family.Read(row, line.RecordText)!;
        reading.Should().Be(new LineReading("no-maximum-hand-size", "you"));
        Family.TryRender(reading).Should().Be(line.RecordText).And.Be("You have no maximum hand size.");
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        Family.Define(reading)!.Value.Should().Equal(new NoMaximumHandSizeDef());

        var card = Written(row);
        card.Definition.Faces[0].Abilities.Should().Contain(new NoMaximumHandSizeDef());
        DefinitionSource.Write(card).Should().Contain(".WithAbility(new NoMaximumHandSizeDef())").And.NotContain(line.Text);
    }

    [Theory]
    [InlineData("Artifact", "{1}")]
    [InlineData("Enchantment", "{1}")]
    [InlineData("Land", null)]
    [InlineData("Creature — Elf", "{1}")]
    public void EveryPermanentKindThatPrintsTheLineWritesTheSameFrame(string type, string? cost)
    {
        var card = Written(Row("Zz Fixture Permanent", type, "You have no maximum hand size.", cost,
            power: type.StartsWith("Creature") ? "1" : null, toughness: type.StartsWith("Creature") ? "1" : null));

        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(new NoMaximumHandSizeDef());
    }

    [Theory]
    [InlineData("Players have no maximum hand size.")]
    [InlineData("You have no maximum hand size for the rest of the game.")]
    [InlineData("You have no maximum hand size until your next turn.")]
    [InlineData("You get an emblem with \"You have no maximum hand size.\"")]
    [InlineData("Enchanted creature has \"You have no maximum hand size.\"")]
    [InlineData("You have no maximum hand size as long as you control a creature.")]
    [InlineData("You have no maximum hand size and don't lose the game for having 0 or less life.")]
    [InlineData("Your maximum hand size is eight.")]
    [InlineData("You have no maximum hand size")]
    [InlineData("you have no maximum hand size.")]
    [InlineData("Opponents have no maximum hand size.")]
    public void NeighboringLinesAreRefused(string line) =>
        Family.Read(Row("Zz Fixture Rock", "Artifact", line, "{1}", null, null), line).Should().BeNull();

    [Fact]
    public void OnlyAPermanentOfOneFace_ReadsTheLineAsAParagraphOfItsOwn()
    {
        const string line = "You have no maximum hand size.";
        Family.Read(Row("Zz Fixture Rock", "Artifact", line, "{1}", null, null), line).Should().NotBeNull();
        Family.Read(null, line).Should().BeNull();
        Family.Read(Row("Zz Fixture Spell", "Sorcery", line, "{1}", null, null), line).Should().BeNull("a sorcery is no permanent");
        Family.Read(Row("Zz Fixture // Other", "Artifact // Artifact", line, "{1}", null, null), line).Should().BeNull();
        Family.Read(Row("Zz Fixture Rock", "Artifact", "Choose one —\n• " + line + "\n• Draw a card.", "{1}", null, null), line)
            .Should().BeNull("a mode is scoped");
    }

    [Theory]
    [InlineData("another-family", "you", null, null)]
    [InlineData("no-maximum-hand-size", "players", null, null)]
    [InlineData("no-maximum-hand-size", "You", null, null)]
    [InlineData("no-maximum-hand-size", "", null, null)]
    [InlineData("no-maximum-hand-size", "you", "land", null)]
    [InlineData("no-maximum-hand-size", "you", null, "while tapped")]
    public void NoncanonicalReadings_NeitherPrintNorDefine(string family, string parameters, string? self, string? rest)
    {
        var reading = new LineReading(family, parameters, self, rest);
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    [Fact]
    public void OnlyTheFrameItselfIsWritten()
    {
        var writer = (IAbilitySourceWriter)Family;
        writer.TryWriteAbility(new NoMaximumHandSizeDef(), "First").Should().NotBeNull()
            .And.Be(writer.TryWriteAbility(new NoMaximumHandSizeDef(), "Second"));
        writer.TryWriteAbility(new EntersTappedDef(), "First").Should().BeNull();
    }
}
