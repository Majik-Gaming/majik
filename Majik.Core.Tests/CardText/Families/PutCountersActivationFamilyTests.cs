using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The activated lines that put +1/+1 counters (CR 602.1, 122.6): what the reader takes, what it leaves, and that
/// a citation reads back to the line it was made from.</summary>
[Trait("NotAGuard", "unit tests of one line family's reader and render")]
public sealed class PutCountersActivationFamilyTests
{
    private static readonly PutCountersActivationFamily Family = new();

    private static CardEntity Card(string text, string type = "Creature — Elf", string name = "Fixture") =>
        new() { Name = name, TypeLine = type, OracleText = text };

    [Theory]
    [InlineData("{T}: Put a +1/+1 counter on this creature.")]
    [InlineData("{4}: Put two +1/+1 counters on Fixture.")]
    [InlineData("Sacrifice this creature: Put a +1/+1 counter on target creature.")]
    [InlineData("{1}, Remove a +1/+1 counter from this creature: Put a +1/+1 counter on target creature.")]
    [InlineData("{2}{G}, {T}: Put a +1/+1 counter on each creature you control with trample.")]
    [InlineData("{T}: Put a +1/+1 counter on each other creature you control.")]
    [InlineData("{1}{W}: Put a +1/+1 counter on enchanted creature.")]
    [InlineData("{3}{W}: Put a +1/+1 counter on another target creature with flying.")]
    [InlineData("{T}: Put a +1/+1 counter on each of up to two target creatures.")]
    [InlineData("{3}: Put a +1/+1 counter on this creature. Activate only as a sorcery.")]
    [InlineData("{3}: Put a +1/+1 counter on this creature. Activate only once each turn.")]
    [InlineData("{T}: Put a charge counter on target artifact.")]
    [InlineData("{2}, {T}: Put two charge counters on target artifact.")]
    [InlineData("{1}, {T}: Put two charge counters on target Spacecraft. Activate only as a sorcery.")]
    [InlineData("{G}{G}: Put a spore counter on target Fungus.")]
    [InlineData("{1}, {T}: Put a fate counter on another target creature.")]
    [InlineData("{T}, Remove an oil counter from this land: Put an oil counter on target artifact or creature you control. Activate only as a sorcery.")]
    public void ALineIsReadAndItsCitationReadsBack(string line)
    {
        var card = Card(line, "Artifact Creature Land");

        var reading = Family.Read(card, line);

        reading.Should().NotBeNull();
        Family.TryRender(reading!).Should().Be(line);
        Family.Uncite(Family.Cite(reading!), card).Should().Be(reading);
        Family.Cite(reading!).Should().NotContain(",");
        Family.Define(reading!).Should().NotBeNull();
    }

    [Theory]
    [InlineData("{T}: Put a +1/+1 counter on it.")]
    [InlineData("{T}: Put a +1/+1 counter on up to two target creatures.")]
    [InlineData("{T}: Put a flying counter on target creature.")]
    [InlineData("{T}: Put a -1/-1 counter on target creature.")]
    [InlineData("{T}: Put six +1/+1 counters on target creature.")]
    [InlineData("{T}: Put X +1/+1 counters on target creature.")]
    [InlineData("{X}{G}: Put a +1/+1 counter on this creature.")]
    [InlineData("{T}: Put a +1/+1 counter on that creature.")]
    [InlineData("{T}: Put a +1/+1 counter on target player.")]
    [InlineData("{T}: Put a +1/+1 counter on this creature and draw a card.")]
    [InlineData("{T}: Put a +1/+1 counter on this creature. Draw a card.")]
    [InlineData("Power-up — {4}: Put a +1/+1 counter on this creature.")]
    [InlineData("Boast — {4}: Put a +1/+1 counter on this creature.")]
    [InlineData("Exile this card from your graveyard: Put a +1/+1 counter on target creature.")]
    [InlineData("When this creature enters, put a +1/+1 counter on target creature.")]
    [InlineData("{T}: Put two charge counters on this artifact.")]
    [InlineData("{T}: Put a charge counter on target player.")]
    [InlineData("{T}: Put a charge counter on up to one target artifact.")]
    [InlineData("{T}: Put a charge counter on each of two target artifacts.")]
    [InlineData("{T}: Put a charge counter on target artifact for each creature you control.")]
    [InlineData("{T}: Put X charge counters on target artifact.")]
    [InlineData("{T}: Put a made-up counter on target artifact.")]
    [InlineData("{T}: Remove a charge counter from target artifact.")]
    [InlineData("{T}: Move a charge counter from this artifact onto target artifact.")]
    [InlineData("When this creature enters, put a charge counter on target artifact.")]
    public void AnotherShapeIsLeftAlone(string line) => Family.Read(Card(line), line).Should().BeNull();

    // A citation names no face, so two faces that print one line could not be told apart.
    [Fact]
    public void ACardWithFacesIsLeftAlone()
    {
        const string line = "{T}: Put a +1/+1 counter on this creature.";
        var card = Card(line);
        Family.Read(card, line).Should().NotBeNull();
        card.Faces = [new("Fixture", TypeLine: card.TypeLine, OracleText: line), new("Back", TypeLine: card.TypeLine)];

        Family.Read(card, line).Should().BeNull();
    }

    [Fact]
    public void AnInstantsLineIsNotAnActivation()
    {
        const string line = "{T}: Put a +1/+1 counter on target creature.";

        Family.Read(Card(line, "Instant"), line).Should().BeNull();
    }
}
