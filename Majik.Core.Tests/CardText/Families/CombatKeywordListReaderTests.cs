using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>Battle cry and the keyword lists with indestructible or hexproof (CR 702.11, 702.12, 702.91).</summary>
public sealed class CombatKeywordListReaderTests
{
    private static readonly CombatKeywordFamily Family = new();

    private static CardEntity Card(string line, string type = "Creature") =>
        new() { Name = "Fixture", TypeLine = type, OracleText = line };

    [Theory]
    [InlineData("Battle cry", "battle cry")]
    [InlineData("Battle cry (Whenever this creature attacks, each other attacking creature gets +1/+0 until end of turn.)", "battle cry")]
    [InlineData("Flying, indestructible", "flying;indestructible")]
    [InlineData("Indestructible, haste", "indestructible;haste")]
    [InlineData("Trample, hexproof, indestructible", "trample;hexproof;indestructible")]
    [InlineData("Hexproof, haste", "hexproof;haste")]
    public void AListIsReadAndPrintsBack(string line, string parameters)
    {
        var reading = Family.Read(Card(line), line);

        reading.Should().NotBeNull();
        reading!.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line.Split(" (")[0]);
    }

    [Fact]
    public void EachKeywordOfAListIsDefinedAsItsMarker() =>
        Family.Define(new LineReading("combat-keyword", "flying;indestructible;battle cry"))!.Value
            .Should().Equal(new AbilityDef.Keyword("Flying"), new AbilityDef.Keyword("Indestructible"),
                new AbilityDef.Keyword("Battle cry"));

    // The one-keyword lines and the deathtouch pair belong to other families; the rest are not a printed keyword list.
    [Theory]
    [InlineData("Indestructible")]
    [InlineData("Hexproof")]
    [InlineData("Deathtouch, indestructible")]
    [InlineData("indestructible, flying")]
    [InlineData("Flying, Indestructible")]
    [InlineData("Battle cry, battle cry")]
    [InlineData("Creatures you control have \"Flying, indestructible.\"")]
    [InlineData("Target creature gains flying and indestructible until end of turn.")]
    [InlineData("Flying, hexproof from black")]
    public void AnythingElseIsLeft(string line) => Family.Read(Card(line), line).Should().BeNull();

    [Theory]
    [InlineData("Artifact")]
    [InlineData("Enchantment")]
    public void OnACardThatIsNoCreatureAndHasNoCrewNothingIsRead(string type) =>
        Family.Read(Card("Battle cry", type), "Battle cry").Should().BeNull();

    [Theory]
    [InlineData("this")]
    [InlineData("indestructible")]
    [InlineData("hexproof")]
    [InlineData("deathtouch;indestructible")]
    public void AReadingAnotherFamilyOwnsIsNotCited(string parameters) =>
        Family.TryRender(new LineReading("combat-keyword", parameters)).Should().BeNull();
}
