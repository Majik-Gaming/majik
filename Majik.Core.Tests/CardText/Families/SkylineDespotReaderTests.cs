using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the complete monarch paragraphs")]
public sealed class SkylineDespotReaderTests
{
    [Theory]
    [InlineData(2, "entry-become-monarch")]
    [InlineData(3, "monarch-upkeep-dragon")]
    public void EachOwnedMonarchParagraphHasItsOwnTypedProof(int ordinal, string partition)
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Skyline Despot")!;
        var line = PrintedLines.Of(card)[ordinal];
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        Assert.StartsWith(partition + ";", reading.Parameters, StringComparison.Ordinal);
        Assert.Equal(line.RecordText, family.TryRender(reading));
        Assert.NotNull(TriggeredLineFamily.Frame(reading));
    }

    [Theory]
    [InlineData("When this creature dies, you become the monarch.")]
    [InlineData("When this creature enters, you may become the monarch.")]
    [InlineData("When this creature enters, target player becomes the monarch.")]
    [InlineData("At the beginning of your upkeep, if you're the monarch, you become the monarch.")]
    [InlineData("At the beginning of your end step, if you're the monarch, create a 5/5 red Dragon creature token with flying.")]
    [InlineData("At the beginning of each upkeep, if you're the monarch, create a 5/5 red Dragon creature token with flying.")]
    [InlineData("At the beginning of your upkeep, create a 5/5 red Dragon creature token with flying.")]
    [InlineData("At the beginning of your upkeep, if you're the monarch, create a 4/5 red Dragon creature token with flying.")]
    [InlineData("At the beginning of your upkeep, if you're the monarch, create a 5/5 green Beast creature token.")]
    [InlineData("At the beginning of your upkeep, if you're the monarch, create two 5/5 red Dragon creature tokens with flying.")]
    [InlineData("At the beginning of your upkeep, if you're the monarch, create a 5/5 red Dragon creature token with flying. Draw a card.")]
    public void OtherEventsConditionsAndEffectsStayUnclaimed(string oracle)
    {
        var card = Fixture(oracle);
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number > 0);
        Assert.Null(new TriggeredLineFamily().Read(card, line));
        var generated = DefinitionGenerator.Generate(card);
        Assert.Null(generated.Card);
        Assert.Contains(generated.Refusals, refusal => refusal.Contains("line 1", StringComparison.Ordinal));
    }

    [Fact]
    public void AnUnsupportedCrownTriggerCannotFallThroughToTheTokenPartitionOrWriter()
    {
        var frame = new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep), new EffectDef.BecomeMonarch())
        {
            If = new ConditionDef.YouAreTheMonarch(),
        };
        var owner = Assert.IsType<EntryBecomeMonarchPartition>(TriggeredLinePartition.OwnerOf(frame));
        Assert.False(owner.Accepts(frame));
        Assert.Null(((IAbilitySourceWriter)new TriggeredLineFamily()).TryWriteAbility(frame, "Monarch fixture"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void AQuotedMonarchLineCannotSupplyTheGrantingCreatureWithThatAbility(int ordinal)
    {
        var skyline = EmbeddedCardRepository.Shared.GetByName("Skyline Despot")!;
        var text = PrintedLines.Of(skyline)[ordinal].RecordText;
        var quoted = "Equipped creature has “Flying\n" + text + "”";
        var family = new TriggeredLineFamily();
        Assert.Null(family.Read(Fixture(quoted), text));

        foreach (var oracle in new[] { text + "\n" + quoted, quoted + "\n" + text })
        {
            var mixed = Fixture(oracle);
            Assert.Null(family.Read(mixed, text));
            Assert.NotNull(family.Read(mixed, Assert.Single(PrintedLines.Of(mixed), line => line.Text == text)));
        }
    }

    private static CardEntity Fixture(string oracle) => new()
    {
        Name = "Monarch fixture", TypeLine = "Creature — Dragon", ManaCost = "{5}{R}{R}",
        Power = "5", Toughness = "5", Layout = "normal", OracleText = oracle,
    };
}
