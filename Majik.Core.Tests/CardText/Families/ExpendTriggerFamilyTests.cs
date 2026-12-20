using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#5665 step 2 — "Whenever you expend N" (CR 700.14): the grammar reads the printed number, renders it back, and
/// refuses every wording the record does not carry; the frame is written as a card's definition.</summary>
[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class ExpendTriggerFamilyTests
{
    private static readonly CardEntity Fixture = new() { Name = "Zz Fixture Raccoon", TypeLine = "Creature — Raccoon" };

    private static TriggeredAbilityDef? Read(string line) => Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, Fixture, out _);

    private static string Render(TriggeredAbilityDef frame)
    {
        var session = Grammar.Engine.Start();
        session.UseTargets([.. frame.Targets]);
        return session.Render(NodeKind.Ability, frame);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(12)]
    public void TheThresholdIsThePrintedNumber_AndRendersBack(int n)
    {
        var line = $"Whenever you expend {n}, put a +1/+1 counter on this creature.";

        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.When.Should().Be(new TriggerDef.Expend(n));
        Render(frame).Should().Be(line);
    }

    [Theory]
    [InlineData("Whenever you expend 0, put a +1/+1 counter on this creature.")]
    [InlineData("Whenever you expend 04, put a +1/+1 counter on this creature.")]
    [InlineData("Whenever you expend four, put a +1/+1 counter on this creature.")]
    [InlineData("Whenever you expend -4, put a +1/+1 counter on this creature.")]
    [InlineData("Whenever you expend 4 or more, put a +1/+1 counter on this creature.")]
    [InlineData("Whenever you expend, put a +1/+1 counter on this creature.")]
    [InlineData("Whenever an opponent expends 4, put a +1/+1 counter on this creature.")]
    [InlineData("When you expend 4, put a +1/+1 counter on this creature.")]
    [InlineData("Whenever you expend 99999999999, put a +1/+1 counter on this creature.")]
    public void AnotherWording_IsNotRead(string line) => Read(line).Should().BeNull(line);

    [Fact]
    public void ThePrintedLine_IsWrittenAsTheTriggeredFrame()
    {
        var row = Row("Zz Fixture Raccoon", text: "Whenever you expend 4, put a +1/+1 counter on this creature.");

        FileOf(row).Should().Contain(
            ".WithAbility(new TriggeredAbilityDef(new TriggerDef.Expend(4),\n            new EffectDef.PutCounters(new Affected.ThisObject(\"this creature\"), CounterType.PlusOnePlusOne, 1)))");
    }

    [Fact]
    public void AnotherThreshold_AnotherEffect_AndAnotherTrigger_AreWrittenAsTheirOwn()
    {
        var counters = new EffectDef.PutCounters(new Affected.ThisObject("this creature"), CounterType.PlusOnePlusOne, 1);
        var four = Hand(new TriggeredAbilityDef(new TriggerDef.Expend(4), counters));
        var eight = Hand(new TriggeredAbilityDef(new TriggerDef.Expend(8), counters));

        DefinitionSource.Write(four).Should().Contain("new TriggerDef.Expend(4)").And.NotContain("Expend(8)");
        DefinitionSource.Write(eight).Should().Contain("new TriggerDef.Expend(8)").And.NotContain("Expend(4)");
    }

    [Theory]
    [InlineData("Whenever you expend 4, you may discard your hand. If you do, draw two cards.")]
    [InlineData("Whenever you expend 4, if you control a creature that is blessed, put a +1/+1 counter on this creature.")]
    public void AnUnsupportedConditionOrEffect_IsRefusedWhole(string line) => Read(line).Should().BeNull();

    [Fact]
    public void AnInterveningCondition_RoundTripsWithTheExpendTrigger()
    {
        const string line = "Whenever you expend 4, if you control a creature, put a +1/+1 counter on this creature.";

        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.When.Should().Be(new TriggerDef.Expend(4));
        frame.If.Should().Be(new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature)));
        Render(frame).Should().Be(line);
    }

    private const string OpponentDamage = "Whenever you expend 4, this creature deals 2 damage to each opponent.";

    [Theory]
    [InlineData(4, 2, "this creature")]
    [InlineData(7, 3, "Zz Fixture Raccoon")]
    public void TheFixedEachOpponentShapeRoundTripsAsUntargetedSourceDamage(int threshold, int amount, string self)
    {
        var line = $"Whenever you expend {threshold}, {self} deals {amount} damage to each opponent.";
        var frame = Assert.IsType<TriggeredAbilityDef>(Read(line));
        frame.When.Should().Be(new TriggerDef.Expend(threshold));
        frame.Targets.Should().BeEmpty();
        frame.Effect.Should().Be(new EffectDef.DealDamage(DamagedPlayers.Opponents, QuantityDef.Of(amount))
        {
            PrintedSource = self,
        });
        Render(frame).Should().Be(line);
    }

    [Theory]
    [InlineData("this creature", "target creature")]
    [InlineData("this creature", "Unrelated Raccoon")]
    [InlineData("each opponent", "each player")]
    [InlineData("each opponent", "target opponent")]
    [InlineData("each opponent", "each opponent and each creature")]
    [InlineData("deals 2 damage", "deals 02 damage")]
    [InlineData("deals 2 damage", "deals 0 damage")]
    [InlineData("deals 2 damage", "deals X damage")]
    [InlineData("deals 2 damage", "may deal 2 damage")]
    [InlineData("this creature deals", "if you control a creature, this creature deals")]
    [InlineData("Whenever you expend 4", "Whenever you cast a creature spell")]
    public void DifferentDealersRecipientsOrTriggerShapesStayUnread(string printed, string alternative) =>
        Read(OpponentDamage.Replace(printed, alternative, StringComparison.Ordinal)).Should().BeNull();

    [Theory]
    [InlineData("Station\n8+| Flying\n" + OpponentDamage)]
    [InlineData("Target creature gains “Flying\n" + OpponentDamage + "”")]
    [InlineData("Equipped creature has “{T}: Create a Dragon token with “Flying\n" + OpponentDamage + "””")]
    [InlineData("Choose one —\n• " + OpponentDamage + "\n• Draw a card.")]
    public void AScopedDamageParagraphIsNotAnOwnedLine(string oracle)
    {
        var row = Row("Zz Fixture Raccoon", text: oracle);
        var family = new TriggeredLineFamily();
        family.Read(row, OpponentDamage).Should().BeNull();
        Grammar.Engine.ReadLine<LineReading>(OpponentDamage, row, out _).Should().BeNull();
        foreach (var occurrence in PrintedLines.Of(row))
            family.Read(row, occurrence).Should().BeNull();
    }
}
