using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LinkedAnchorChoiceInAGameTests
{
    [Fact]
    public void BothAnchorsAreReadFromOneOwnedEntryChoiceAndWrittenAsLinkedTriggers()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Siege)!;
        var line = Assert.Single(PrintedLines.Of(card).Skip(1));
        Assert.False(line.IsModal);
        line.Parts.Skip(1).Select(part => part.Section).Should()
            .Equal(new LineSection(SectionKind.Anchor, Khans), new LineSection(SectionKind.Anchor, Dragons));
        var family = new LinkedAnchorTriggerFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        family.TryRender(reading).Should().Be(line.RecordText);
        family.Uncite(family.Cite(reading), card).Should().Be(reading);
        Grammar.Engine.ReadLine<LineReading>(line, card, out _).Should().Be(reading);
        var frame = Assert.IsType<LinkedAnchorTriggersDef>(Assert.Single(family.Define(reading)!.Value));
        frame.FirstTrigger.Effect.Should().Be(new EffectDef.ExileTopForPlay(1));
        frame.SecondTrigger.When.Should().BeOfType<TriggerDef.ObjectLeaves>().Which.To.Should().Be(DepartureEvent.Leaves);
        frame.SecondTrigger.Targets.Should().Equal(TargetSpec.AnyTarget());
        var changedDamage = new TriggeredAbilityDef(frame.SecondTrigger.When,
            new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(2)) { PrintedSource = "this enchantment" },
            frame.SecondTrigger.Targets);
        var writer = (IAbilitySourceWriter)family;
        writer.TryWriteAbility(frame, Siege).Should().NotBeNull();
        writer.TryWriteAbility(new LinkedAnchorTriggersDef(frame.First, frame.FirstTrigger, frame.Second, changedDamage), Siege)
            .Should().BeNull();
    }

    [Theory]
    [InlineData("1 damage", "2 damage")]
    [InlineData("this enchantment deals", "that creature deals")]
    [InlineData("any target", "target opponent")]
    [InlineData("a creature you control", "another creature you control")]
    [InlineData("leaves the battlefield", "dies")]
    [InlineData("Until end of turn", "Until end of your next turn")]
    [InlineData("• Dragons", "Dragons")]
    [InlineData("choose Khans or Dragons.", "choose one —")]
    public void ChangingEitherLinkedAbilityRefusesTheWholeReading(string oldText, string replacement)
    {
        var original = EmbeddedCardRepository.Shared.GetByName(Siege)!;
        var oracle = original.OracleText!.Replace(oldText, replacement, StringComparison.Ordinal);
        Assert.NotEqual(original.OracleText, oracle);
        var host = Host(oracle);
        var family = new LinkedAnchorTriggerFamily();
        foreach (var line in PrintedLines.Of(host))
            family.Read(host, line).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(host, oracle).Should().BeFalse();
        DefinitionGenerator.Generate(host).Card.Should().BeNull();
    }

    [Theory]
    [InlineData("Target enchantment gains “", "”")]
    [InlineData("Station\n7+ | Flying\n", "")]
    [InlineData("", "\n• Draw a card.")]
    public void DetachedOrScopedChoicesAreNotOwned(string prefix, string suffix)
    {
        var original = EmbeddedCardRepository.Shared.GetByName(Siege)!;
        var host = Host(prefix + original.OracleText + suffix);
        var family = new LinkedAnchorTriggerFamily();
        foreach (var line in PrintedLines.Of(host))
            family.Read(host, line).Should().BeNull();
        var own = PrintedLines.Of(original)[1];
        family.Read(host, own).Should().BeNull();
        family.Read(original, own with { }).Should().BeNull();
    }

    private static CardEntity Host(string oracle) => new()
    {
        Name = "Anchor Fixture", TypeLine = "Enchantment", Layout = "normal", OracleText = oracle, ManaCost = "{3}{R}",
    };
}
