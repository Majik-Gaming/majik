using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#5662 step 2 — the reader and writer of "{cost}, {T}: You may play the exiled card without paying its mana cost if
/// &lt;condition&gt;." (CR 602.1, 608.2c, 608.2g, 702.75a, 607.2a).</summary>
[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class PlayExiledCardActivationFamilyWriterTests
{
    private const string Tail = "You may play the exiled card without paying its mana cost if ";
    private readonly PlayExiledCardActivationFamily _family = new();

    [Theory]
    [InlineData("{G}, {T}: ", "creatures you control have total power 10 or greater.", "total-power")]
    [InlineData("{R}, {T}: ", "an opponent was dealt 7 or more damage this turn.", "opponent-damage")]
    [InlineData("{W}, {T}: ", "you attacked with three or more creatures this turn.", "attacked")]
    [InlineData("{B}, {T}: ", "each player has no cards in hand.", "no-cards-in-hand")]
    [InlineData("{U}, {T}: ", "a library has twenty or fewer cards in it.", "library-size")]
    [InlineData("{2}, {T}: ", "you control four or more artifacts.", "controls")]
    public void ReadsTheLineRendersItBackAndCitesIt(string costs, string condition, string partition)
    {
        var text = costs + Tail + condition;
        var row = Row("Fixture", typeLine: "Land", text: text, cost: null, power: null, toughness: null);
        var reading = _family.Read(row, text);
        reading.Should().NotBeNull();
        PlayExiledCardActivationFamily.PartitionOf(reading!).Should().Be(partition);
        _family.TryRender(reading).Should().Be(text);
        _family.Uncite(_family.Cite(reading), row).Should().Be(reading);
    }

    [Theory]
    [InlineData("{G}, {T}: You may play the exiled card without paying its mana cost.")] // no condition: another line
    [InlineData("{G}, {T}: You may play the exiled card if creatures you control have total power 10 or greater.")]
    [InlineData("{G}, {T}: You may play the exiled cards without paying their mana costs if creatures you control have total power 10 or greater.")]
    [InlineData("{G}, {T}: You may play the exiled card without paying its mana cost if creatures you control have total power 10 or greater. Draw a card.")]
    [InlineData("{G}, {T}: You must play the exiled card without paying its mana cost if creatures you control have total power 10 or greater.")]
    [InlineData("{G}, {T}: You may play the exiled card without paying its mana cost if creatures you control have total power ten or greater.")]
    [InlineData("{G}, {T}: You may play the exiled card without paying its mana cost if an opponent was dealt 0 or more damage this turn.")]
    [InlineData("{G}, {T}: You may play the exiled card without paying its mana cost if you attacked with one or more creatures this turn.")]
    [InlineData("{G}, {T}: You may play the exiled card without paying its mana cost if a library has twenty-one or fewer cards in it.")]
    [InlineData("Activate only as a sorcery. {G}, {T}: You may play the exiled card without paying its mana cost if each player has no cards in hand.")]
    public void RejectsOtherWordings(string text) =>
        _family.Read(Row("Fixture", typeLine: "Land", text: text, cost: null, power: null, toughness: null), text).Should().BeNull();

    [Theory]
    [InlineData("Sorcery")]
    [InlineData("Instant")]
    public void RejectsASpell(string types)
    {
        var text = "{G}, {T}: " + Tail + "each player has no cards in hand.";
        _family.Read(Row("Fixture", typeLine: types, text: text, cost: null, power: null, toughness: null), text).Should().BeNull();
    }

    [Fact]
    public void IsWrittenAsTheTypedAbility()
    {
        var text = "{G}, {T}: " + Tail + "creatures you control have total power 10 or greater.";
        FileOf(Row("Zz Fixture Access", typeLine: "Land", text: text, cost: null, power: null, toughness: null)).Should().Contain(
            "new EffectDef.PlayExiledCard(new ConditionDef.CreaturesYouControlTotalPower(10))").And.Contain("TimingDef.AnyTime")
            .And.NotContain("exiled card");
    }

    [Fact]
    public void AnotherEffectConditionOrTargetHasNoWriter()
    {
        var unconditional = () => DefinitionSource.Write(Hand(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), Seq<TargetSpec>.Empty, new EffectDef.PlayExiledCard(), TimingDef.AnyTime)));
        unconditional.Should().Throw<NotSupportedException>();
        var targeted = () => DefinitionSource.Write(Hand(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), Seq.Of(TargetSpec.CreaturePermanent),
            new EffectDef.PlayExiledCard(new ConditionDef.EachPlayerHasNoCardsInHand()), TimingDef.AnyTime)));
        targeted.Should().Throw<NotSupportedException>();
        var sorcerySpeed = () => DefinitionSource.Write(Hand(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), Seq<TargetSpec>.Empty,
            new EffectDef.PlayExiledCard(new ConditionDef.EachPlayerHasNoCardsInHand()), TimingDef.Sorcery)));
        sorcerySpeed.Should().Throw<NotSupportedException>();
    }
}
