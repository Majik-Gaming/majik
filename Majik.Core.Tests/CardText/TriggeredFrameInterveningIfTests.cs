using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #6301 step 1 — the intervening "if" of a triggered line (CR 603.4): the one slot <see cref="TriggeredAbilityDef.If"/>, read from the
/// words between the trigger and the effect by the condition families, printed back as printed, and refused whole when anything
/// about it is more than the battlefield and the players.
/// </summary>
[Trait("NotAGuard", "unit tests of one frame family's reader")]
public sealed class TriggeredFrameInterveningIfTests
{
    private static CardEntity Creature(string name = "Zz Fixture Warden") => new() { Name = name, TypeLine = "Creature — Bird" };

    private static TriggeredAbilityDef? Read(string line, CardEntity? card = null) =>
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, card ?? Creature(), out _);

    private static string Render(TriggeredAbilityDef frame)
    {
        var session = Grammar.Engine.Start();
        session.UseTargets([.. frame.Targets]);
        return session.Render(NodeKind.Ability, frame);
    }

    [Fact]
    public void TheConditionIsTheSlotOfTheFrame_AndTheEffectKeepsOnlyItsOwnWords()
    {
        var line = "Whenever this creature attacks, if you control a creature with power 4 or greater, this creature gets +1/+1 until end of turn.";

        var frame = Read(line)!;

        frame.If.Should().Be(new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4)));
        frame.When.Should().Be(new TriggerDef.AttacksSelf("this creature"));
        frame.Effect.Should().BeOfType<EffectDef.ModifyPt>();
        Render(frame).Should().Be(line);
        Read(line.Replace("if you control a creature with power 4 or greater, ", "")).Should().NotBeNull().And.Match<TriggeredAbilityDef>(f => f.If == null);
    }

    [Theory]
    [InlineData("When this creature enters, if you control three or more artifacts, this creature gets +3/+3 until end of turn.")]
    [InlineData("Whenever this creature attacks, if you control a Mountain, it gets +2/+0 until end of turn.")]
    [InlineData("At the beginning of your upkeep, if you control an artifact, target creature gets +1/+1 until end of turn.")]
    [InlineData("At the beginning of your end step, if you're the monarch, put a +1/+1 counter on this creature.")]
    [InlineData("At the beginning of combat on your turn, if you control another creature with power 4 or greater, put a +1/+1 counter on this creature.")]
    [InlineData("Ferocious — Whenever this creature attacks, if you control a creature with power 4 or greater, this creature gets +1/+1 until end of turn.")]
    [InlineData("At the beginning of your upkeep, if you control five or more lands, put four +1/+1 counters on this creature.")]
    public void AnInterveningIf_IsReadAndRendersBackAsPrinted(string line)
    {
        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.If.Should().NotBeNull();
        frame.If!.AsksTheSource.Should().BeFalse();
        Render(frame).Should().Be(line);
    }

    [Theory]
    [InlineData("Whenever another creature you control enters, if you control a Mountain, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever this creature attacks, if you control a Wizard, draw a card.")]
    public void AnUnprovedInterveningIf_RetainsItsConditionWithoutAClaim(string line)
    {
        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.If.Should().NotBeNull();
        Render(frame).Should().Be(line);
        DefinitionGenerator.Readers.Should().NotContain(family => family.Read(Creature(), line) != null);
    }

    [Fact]
    public void AnOptionalCounterRetainsItsInterveningIf()
    {
        const string line = "Whenever this creature attacks, if you control a Mountain, you may put a +1/+1 counter on target creature.";
        var frame = Read(line).Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.If.Should().Be(new ConditionDef.YouControl(ObjectFilter.Is(CardSubtype.Mountain)));
        frame.Optional.Should().BeTrue();
        Render(frame).Should().Be(line);
    }

    [Theory]
    // A condition with a word the condition families do not read: the whole line is refused, never read as unconditional.
    [InlineData("Whenever this creature attacks, if you control a creature that is blessed, it gets +1/+1 until end of turn.")]
    [InlineData("Whenever this creature attacks, if you control a creature that is blessed, you may put a +1/+1 counter on target creature.")]
    [InlineData("Whenever this creature attacks, if an opponent has more life than you, it gets +1/+1 until end of turn.")]
    // CR 603.4: the condition is before the effect and after the event, nowhere else.
    [InlineData("Whenever this creature attacks, it gets +1/+1 until end of turn if you control a Mountain.")]
    [InlineData("Whenever this creature attacks, it gets +1/+1 until end of turn. If you control a Mountain, it gains flying until end of turn.")]
    [InlineData("Whenever this creature attacks, you may draw a card if you control a Mountain.")]
    [InlineData("If you control a Mountain, whenever this creature attacks, it gets +1/+1 until end of turn.")]
    // Two conditions are no one slot.
    [InlineData("Whenever this creature attacks, if you control a Mountain, if you control a Forest, it gets +1/+1 until end of turn.")]
    // No effect after the condition.
    [InlineData("Whenever this creature attacks, if you control a Mountain.")]
    public void AConditionAnywhereElseOrWithAWordNoFamilyReads_IsNotRead(string line) => Read(line).Should().BeNull();

    // Step 1 reads a condition about the players and the battlefield, never about the source (it is read from the live card, and
    // a source that has left is read as it last existed, CR 113.7a, 608.2h).
    [Theory]
    [InlineData("Whenever this creature attacks, if its power is 4 or greater, it gets +1/+1 until end of turn.")]
    [InlineData("Whenever this creature attacks, if this creature has two or more +1/+1 counters on it, it gets +1/+1 until end of turn.")]
    [InlineData("Whenever this creature attacks, if it's attacking alone, it gets +1/+1 until end of turn.")]
    [InlineData("Whenever this creature attacks, if it's equipped, it gets +1/+1 until end of turn.")]
    public void AConditionAboutTheSource_IsNotReadInStep1(string line) => Read(line).Should().BeNull();

    // CR 603.10: a trigger that looks back at the source leaving is matched before the move, and its condition would count the
    // leaving permanent as it stands.
    [Theory]
    [InlineData("When this creature dies, if you control no other creatures, target creature gets +1/+1 until end of turn.", typeof(ConditionDef.YouControlNone))]
    [InlineData("When this creature dies, if you control a Mountain, target creature gets +1/+1 until end of turn.", typeof(ConditionDef.YouControl))]
    [InlineData("When this creature enters or dies, if you control a Mountain, put a +1/+1 counter on target creature.", typeof(ConditionDef.YouControl))]
    public void AControlConditionOnALookBackTriggerIsRead(string line, Type condition) =>
        (Read(line)?.If).Should().BeOfType(condition);

    [Fact]
    public void TheConditionsAskedOfTheSource_AreTheFourThatReadTheLiveCard()
    {
        new ConditionDef.PowerIs("Its", 4, true).AsksTheSource.Should().BeTrue();
        new ConditionDef.SelfHasCounters(CounterType.PlusOnePlusOne, 2).AsksTheSource.Should().BeTrue();
        new ConditionDef.HasAttached(CardSubtype.Equipment).AsksTheSource.Should().BeTrue();
        new ConditionDef.AttackingAlone().AsksTheSource.Should().BeTrue();
        new ConditionDef.YouAreTheMonarch().AsksTheSource.Should().BeFalse();
        new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other).AsksTheSource.Should().BeFalse();
        // A filter that compares with the source itself is a question about it.
        new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerLessThanSource).AsksTheSource.Should().BeTrue();
    }

    [Fact]
    public void ADifferentConditionOrEffect_IsADifferentFrame()
    {
        var same = Read("Whenever this creature attacks, if you control a Mountain, it gets +1/+1 until end of turn.");
        Read("Whenever this creature attacks, if you control a Forest, it gets +1/+1 until end of turn.").Should().NotBe(same);
        Read("Whenever this creature attacks, it gets +1/+1 until end of turn.").Should().NotBe(same);
        same!.If.Should().Be(new ConditionDef.YouControl(ObjectFilter.Is(CardSubtype.Mountain)));
    }

    [Fact]
    public void AFrameWithACondition_IsWrittenAsTheSlotAndNothingElse()
    {
        var frame = Read("At the beginning of your upkeep, if you control a creature with power 4 or greater, draw a card.")!;

        var written = AbilitySource.Writers.Select(w => w.Writer.TryWriteAbility(frame, Creature().Name)).OfType<AbilitySourceCall>().ToList();

        // Never the frame without its condition: the call spells the slot.
        written.Should().ContainSingle().Which.Call.Should().Contain("If = new ConditionDef.YouControl(")
            .And.Contain("ObjectFilter.PowerAtLeast(4)");
    }
    [Theory]
    [InlineData("this creature has fewer than three charge counters on it", true)]
    [InlineData("this artifact has fewer than three charge counters on it", false)]
    [InlineData("this creature has fewer than three imaginary counters on it", false)]
    [InlineData("this creature has fewer than three charge counter on it", false)]
    [InlineData("it has fewer than three charge counters on it", false)]
    [InlineData("this creature has fewer than three page counters on it", false)]
    public void ACastThresholdNamesTheSourceAndTheCounterBeingPlaced(string condition, bool claims)
    {
        var line = $"Whenever you cast an instant or sorcery spell, if {condition}, put a charge counter on it.";
        var frame = Read(line);
        if (!claims)
        {
            frame.Should().BeNull();
            return;
        }

        frame!.If.Should().Be(new ConditionDef.SelfHasFewerCounters(CounterType.Charge, 3, "this creature"));
        frame.Effect.Should().Be(new EffectDef.PutCounters(new Affected.ThisObject("it"), CounterType.Charge, 1));
        Render(frame).Should().Be(line);
    }

}
