using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #6546 step A — the one reader for the printed filter words ("another creature you control",
/// "a nontoken creature with power 4 or greater") and the enters trigger built on it: what it reads reads back as
/// printed, and a word whose meaning the record does not carry is refused, never dropped.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ObjectEntersReaderTests
{
    private static CardEntity Creature() => new() { Name = "Zz Fixture Warden", TypeLine = "Creature — Bird" };

    private static TriggeredAbilityDef? Read(string line) =>
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, Creature(), out _);

    private static string Render(TriggeredAbilityDef frame)
    {
        var session = Grammar.Engine.Start();
        session.UseTargets([.. frame.Targets]);
        return session.Render(NodeKind.Ability, frame);
    }

    [Theory]
    [InlineData("Whenever another creature you control enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature you control enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature an opponent controls enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever this creature or another creature you control enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever one or more creatures you control enter, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature you control with power 4 or greater enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a nontoken creature you control enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever an artifact you control enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever this creature or another nontoken legendary permanent you control enters, create a Food token.")]
    [InlineData("Whenever this creature or another creature you control with power 4 or greater enters, put a +1/+1 counter on each creature you control.")]
    [InlineData("Whenever this creature or another nontoken Doctor or Human creature you control enters, put a +1/+1 counter on each creature you control.")]
    public void AnEntersLine_IsReadAndRendersBackAsPrinted(string line)
    {
        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.When.Should().BeOfType<TriggerDef.ObjectEnters>();
        Render(frame).Should().Be(line);
    }

    [Fact]
    public void AnOptionalEntryCounterRetainsItsTarget()
    {
        const string line = "Whenever another creature you control enters, you may put a +1/+1 counter on target creature.";
        var frame = Read(line).Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.When.Should().BeOfType<TriggerDef.ObjectEnters>();
        frame.Optional.Should().BeTrue();
        frame.Targets.Should().ContainSingle();
        Render(frame).Should().Be(line);
    }

    // "You" was added to TriggerPlayer for "you control": the record of combat damage must not take it for any player.
    [Fact]
    public void CombatDamageToYou_IsNotTheEventOfCombatDamageToAPlayer() =>
        FluentActions.Invoking(() => new TriggerDef.CombatDamageSelf(TriggerPlayer.You)).Should().Throw<ArgumentOutOfRangeException>();

    // The frame reads these, and no game proves them yet (#6297): the line family must not claim them, so no card is released
    // through them. When their games exist, the partition moves to TriggeredLineFamily.Proved and these lines leave the list.
    [Theory]
    [InlineData("Whenever a creature an opponent controls enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature enters under an opponent's control, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a land an opponent controls enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever one or more creatures you control enter, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever one or more artifacts an opponent controls enter, target creature gets +1/+1 until end of turn.")]
    public void AnEntersLineOfAnUnprovedPartition_IsReadByTheFrame_AndClaimedByNoFamily(string line)
    {
        Read(line).Should().NotBeNull("the frame reads it");

        DefinitionGenerator.Readers.Where(family => family.Read(Creature(), line) is not null).Should().BeEmpty();
        var family = DefinitionGenerator.Readers.OfType<TriggeredLineFamily>().Single();
        family.Info.PartitionsOrDefault.Should().NotContain([TriggeredLineFamily.ObjectEntersOpponents, TriggeredLineFamily.ObjectEntersBatch]);
    }

    [Theory]
    // The filter has words the record does not carry.
    [InlineData("Whenever a creature you control with mana value 3 or greater enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature of the chosen type enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature you control enters this turn, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature you control enters tapped, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever another creature you control enters tapped, you may put a +1/+1 counter on target creature.")]
    public void AnEntersLineWithAWordNoRecordCarries_IsRefused(string line) =>
        Read(line).Should().BeNull();
}
