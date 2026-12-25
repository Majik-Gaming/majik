using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#5662 — the reader and writer of "When this creature leaves the battlefield, put the exiled card into its
/// owner's hand." (CR 603.6c, 607.2a, 400.7, 109.5).</summary>
[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class LeavesReturnExiledWriterTests
{
    private const string Line = "When this creature leaves the battlefield, put the exiled card into its owner's hand.";
    private readonly LeavesReturnExiledFamily _family = new();

    [Fact]
    public void ReadsTheLineAndRendersItBack()
    {
        var row = Row("Fixture", text: Line);
        var reading = _family.Read(row, Line);
        reading.Should().NotBeNull();
        _family.TryRender(reading!).Should().Be("When ~ leaves the battlefield, put the exiled card into its owner's hand.");
        _family.Uncite(_family.Cite(reading!), row).Should().Be(reading);
    }

    [Theory]
    [InlineData("When this creature leaves the battlefield, put the exiled cards into their owner's hand.")]
    [InlineData("When this creature dies, put the exiled card into its owner's hand.")]
    [InlineData("Whenever this creature leaves the battlefield, put the exiled card into its owner's hand.")]
    [InlineData("When this creature leaves the battlefield, put the exiled card into its owner's hand and draw a card.")]
    [InlineData("When this creature leaves the battlefield, you may put the exiled card into its owner's hand.")]
    public void RejectsOtherWordings(string text) => _family.Read(Row("Fixture", text: text), text).Should().BeNull();

    [Theory]
    [InlineData("Sorcery")]
    [InlineData("Creature — Bird // Creature — Fish")]
    [InlineData("Artifact")]
    public void RejectsWhatIsNotOneCreature(string types) =>
        _family.Read(Row("Fixture", typeLine: types, text: Line), Line).Should().BeNull();

    [Fact]
    public void IsWrittenAsTheTypedTrigger()
    {
        // CR 607.2a: the card it returns is one a linked ability exiled, here hideaway.
        FileOf(Row("Zz Fixture Leaver", text: "Hideaway 4\n" + Line)).Should().Contain(
            ".WithAbility(new TriggeredAbilityDef(new TriggerDef.LeavesSelf(), new EffectDef.ReturnExiledToHand()))")
            .And.NotContain("leaves the battlefield");
    }

    [Fact]
    public void AnotherEffectOrATargetHasNoWriter()
    {
        var other = () => DefinitionSource.Write(Hand(new TriggeredAbilityDef(new TriggerDef.LeavesSelf(),
            new EffectDef.Draw(new QuantityDef.Fixed(1)))));
        other.Should().Throw<NotSupportedException>();
        var targeted = () => DefinitionSource.Write(Hand(new TriggeredAbilityDef(new TriggerDef.LeavesSelf(),
            new EffectDef.ReturnExiledToHand(), Seq.Of(TargetSpec.CreaturePermanent))));
        targeted.Should().Throw<NotSupportedException>();
    }
}
