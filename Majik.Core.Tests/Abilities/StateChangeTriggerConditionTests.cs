using FluentAssertions;
using Majik.Core.Abilities;
using Moq;
using Xunit;

namespace Majik.Core.Tests.Abilities;

public class StateChangeTriggerConditionTests
{
    private readonly Mock<ITriggeredAbility> _ability = new();

    [Fact]
    public void AStatePredicateReportsItsCurrentValue()
    {
        var live = false;
        var cond = new StateChangeTriggerCondition(() => live);

        cond.Holds().Should().BeFalse();
        live = true;
        cond.Holds().Should().BeTrue();
        cond.Holds().Should().BeTrue();
        live = false;
        cond.Holds().Should().BeFalse();
    }

    [Fact]
    public void EventType_IsStateChangeSentinel()
    {
        var cond = new StateChangeTriggerCondition(() => true);

        cond.EventType.Should().Be(typeof(StateChangeTriggerCondition));
    }

    [Fact]
    public void Matches_AlwaysFalse_ForGameEvents()
    {
        var cond = new StateChangeTriggerCondition(() => true);
        var fakeEvent = new Mock<Majik.Core.Events.GameEvent>().Object;

        cond.Matches(fakeEvent, _ability.Object).Should().BeFalse();
    }
}
