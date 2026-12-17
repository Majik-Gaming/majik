using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class EntersDamageTargetOpponentWriterTests
{
    private const string Name = "Zz Fixture Desert";
    private const string Printed = "When this land enters, it deals 1 damage to target opponent.";
    private static readonly EntersDamageTargetOpponentFamily Family = new();

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(12)]
    public void WritesTheExactFrame(int amount)
    {
        var card = Written(Row(Name, "Land — Desert", $"When this land enters, it deals {amount} damage to target opponent.",
            cost: null, power: null, toughness: null));
        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(Frame(amount, 0, TargetSpec.Opponent()));
        DefinitionSource.Write(card).Should().Contain($"new QuantityDef.Fixed({amount})), Seq.Of(TargetSpec.Opponent())");
    }

    [Theory]
    [InlineData("When this creature enters, it deals 1 damage to target opponent.")]
    [InlineData("When this land enters, it deals 1 damage to you.")]
    [InlineData("When this land enters, it deals 1 damage to each player.")]
    [InlineData("When this land enters, it deals 1 damage to any target.")]
    [InlineData("When this land enters, it deals 1 damage to target player.")]
    [InlineData("When this land enters, it deals 1 damage to target player or planeswalker.")]
    [InlineData("When this land enters, it may deal 1 damage to target opponent.")]
    [InlineData("When this land enters, it deals 1 damage to target opponent. Draw a card.")]
    [InlineData("When this land enters, it deals 0 damage to target opponent.")]
    [InlineData("When this land enters, it deals 01 damage to target opponent.")]
    [InlineData("When this land enters, it deals 2147483648 damage to target opponent.")]
    public void RejectsNearMisses(string line) => Family.Read(Row(Name, "Land", line), line).Should().BeNull();

    [Fact]
    public void RequiresAnUnscopedParagraphOnASingleFaceLand()
    {
        Family.Read(Row(Name, "Artifact", Printed), Printed).Should().BeNull();
        Family.Read(Row(Name, "Land // Land", Printed), Printed).Should().BeNull();
        Family.Read(Row(Name, "Land", $"Choose one —\n• {Printed}\n• Draw a card."), Printed).Should().BeNull();
    }

    [Theory]
    [InlineData(0, 0, "target opponent", 1, 1)]
    [InlineData(1, 1, "target opponent", 1, 1)]
    [InlineData(1, 0, "target player", 1, 1)]
    [InlineData(1, 0, "target opponent", 0, 1)]
    [InlineData(1, 0, "target opponent", 1, 2)]
    public void RefusesFramesThatChangeTheAmountSlotOrRequest(int amount, int slot, string request, int min, int max) =>
        ((IAbilitySourceWriter)Family).TryWriteAbility(Frame(amount, slot, TargetSpec.Target(request, min, max)), Name)
            .Should().BeNull();

    private static TriggeredAbilityDef Frame(int amount, int slot, TargetSpec request) => new(new TriggerDef.EntersSelf(),
        new EffectDef.DealDamage(new Affected.Target(slot), new QuantityDef.Fixed(amount)), Seq.Of(request));
}
