using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #6546 step A — the one reader for the printed filter words ("another creature you control",
/// "a nontoken creature with power 4 or greater") and the enters trigger built on it: what it reads reads back as
/// printed, and a word whose meaning the record does not carry is refused, never dropped.
/// </summary>
[Trait("NotAGuard", "unit tests of one reader and one frame family")]
public sealed class ObjectEntersReaderTests
{
    private static CardEntity Creature() => new() { Name = "Zz Fixture Warden", TypeLine = "Creature — Bird" };

    private static TriggeredAbilityDef? Read(string line) =>
        Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, Creature(), out _);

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
    public void AnEntersLine_IsReadAndRendersBackAsPrinted(string line)
    {
        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.When.Should().BeOfType<TriggerDef.ObjectEnters>();
        Render(frame).Should().Be(line);
    }

    [Theory]
    // The filter has words the record does not carry.
    [InlineData("Whenever a creature you control with mana value 3 or greater enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature of the chosen type enters, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature you control enters this turn, target creature gets +1/+1 until end of turn.")]
    [InlineData("Whenever a creature you control enters tapped, target creature gets +1/+1 until end of turn.")]
    // CR 603.5: "you may" is not read.
    [InlineData("Whenever another creature you control enters, you may put a +1/+1 counter on target creature.")]
    // CR 603.4: an intervening "if" is not read.
    [InlineData("Whenever another creature you control enters, if you control a Mountain, target creature gets +1/+1 until end of turn.")]
    public void AnEntersLineWithAWordNoRecordCarries_IsRefused(string line) =>
        Read(line).Should().BeNull();
}
