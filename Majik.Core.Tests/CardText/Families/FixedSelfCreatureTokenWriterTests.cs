using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the fixed self-trigger shape's reader and writer")]
public sealed class FixedSelfCreatureTokenWriterTests
{
    private static readonly TriggeredLineFamily Family = new();

    [Theory]
    [InlineData("Goblin Instigator", TriggeredLineFamily.Enters, 1)]
    [InlineData("Goblin Gang Leader", TriggeredLineFamily.Enters, 2)]
    [InlineData("Doomed Traveler", TriggeredLineFamily.Dies, 1)]
    [InlineData("Mausoleum Guard", TriggeredLineFamily.Dies, 2)]
    public void TheWholePrintedLineBuildsOneTypedFrame(string name, string partition, int count)
    {
        var card = Pool(name);
        var printed = Assert.Single(PrintedLines.Of(card), line => line.Number == 1);
        var reading = Family.Read(card, printed)!;
        Family.TryRender(reading).Should().Be(printed.Text);
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        reading.Parameters.Should().StartWith(partition + ";");
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        Assert.IsType<EffectDef.CreateCreatureTokens>(frame.Effect).Count.Should().Be(QuantityDef.Of(count));
        DefinitionSource.Write(Written(card)).Should()
            .Contain($"new EffectDef.CreateCreatureTokens(new QuantityDef.Fixed({count}),")
            .And.NotContain(printed.Text);
    }

    [Theory]
    [InlineData("Whenever you attack, create three 1/1 red Goblin creature tokens.")]
    [InlineData("Whenever another creature dies, create two 1/1 colorless Golem artifact creature tokens.")]
    [InlineData("At the beginning of your upkeep, create two 1/1 red Goblin creature tokens with flying and haste.")]
    [InlineData("When this creature enters or dies, create a 1/1 red Goblin creature token.")]
    [InlineData("When this creature enters, you may create a 1/1 red Goblin creature token.")]
    [InlineData("When this creature enters, create two 1/1 red Goblin creature tokens. If you do, draw a card.")]
    [InlineData("When another creature enters, create two 1/1 red Goblin creature tokens.")]
    [InlineData("When this creature enters, create a 1/1 red Goblin creature tokens.")]
    [InlineData("Station\n4+ — When this creature enters, create a 1/1 red Goblin creature token.")]
    [InlineData("This creature has \"When this creature enters, create a 1/1 red Goblin creature token.\"")]
    public void UnsupportedOrUnownedParagraphsReceiveNoClaim(string text)
    {
        var row = Row("Fixture Source", typeLine: "Creature — Goblin", text: text);
        PrintedLines.Of(row).Should().OnlyContain(line => Family.Read(row, line) == null);
    }

    [Fact]
    public void TheExistingOwnerStillWritesTheCatPair()
    {
        var card = Pool("Esika's Chariot");
        var printed = Assert.Single(PrintedLines.Of(card), line => line.Text.Contains("create two", StringComparison.Ordinal));
        var family = new SelfTokenActionsFamily();
        var read = family.Read(card, printed)!;
        Family.Read(card, printed).Should().BeNull();
        var frame = Assert.Single(family.Define(read)!.Value);
        ((IAbilitySourceWriter)Family).TryWriteAbility(frame, card.Name).Should().BeNull();
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, card.Name).Should().NotBeNull();
    }
}
