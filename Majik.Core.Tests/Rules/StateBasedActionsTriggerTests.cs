using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Rules;

/// <summary>
/// State triggers are evaluated when the board changes and before priority (CR 603.8).
/// </summary>
public class StateBasedActionsTriggerTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private TriggerManager _triggers => _game.Services.Triggers;
    private StateBasedActions _sba => _game.Services.StateBasedActions;

    [Fact]
    public void CheckStateBasedActions_FiresStateChangeTrigger_WhenConditionRises()
    {
        var threshold = false;
        var source = _game.Place(_alice, new Creature("Watcher", "1W", 1, 1));
        var stateChange = new StateChangeTriggerCondition(() => threshold);
        var ability = new TriggeredAbility(source, _alice, stateChange);
        _triggers.RegisterTriggeredAbility(ability);

        // Threshold not met yet — no trigger.
        _sba.CheckStateBasedActions(new[] { _alice }, Array.Empty<ICard>());
        _triggers.PendingCount.Should().Be(0);

        // Threshold flips true — trigger fires once.
        threshold = true;
        _sba.CheckStateBasedActions(new[] { _alice }, Array.Empty<ICard>());
        _triggers.PendingCount.Should().Be(1);
    }

    [Fact]
    public void CheckStateBasedActions_DoesNotRefire_WhileConditionStaysTrue()
    {
        var source = _game.Place(_alice, new Creature("Watcher", "1W", 1, 1));
        var ability = new TriggeredAbility(source, _alice,
            new StateChangeTriggerCondition(() => true));
        _triggers.RegisterTriggeredAbility(ability);

        _sba.CheckStateBasedActions(new[] { _alice }, Array.Empty<ICard>());
        _sba.CheckStateBasedActions(new[] { _alice }, Array.Empty<ICard>());

        _triggers.PendingCount.Should().Be(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void ASettledChangeChecksOnlyRegisteredStatePredicates(int sources)
    {
        var checks = 0;
        for (var i = 0; i < sources; i++)
        {
            var bearer = _game.Place(_alice, new Creature("Watcher", "", 1, 1));
            _triggers.RegisterTriggeredAbility(new TriggeredAbility(bearer, _alice,
                new StateChangeTriggerCondition(() =>
                {
                    checks++;
                    return false;
                })));
        }
        var before = checks;
        _game.Services.Effects.BumpGeneration();
        (checks - before).Should().Be(sources);
        _triggers.PendingCount.Should().Be(0);
    }

    [Fact]
    public void CheckingAStateWithNoStateTriggersAllocatesNothing()
    {
        for (var i = 0; i < 100; i++) _game.Place(_alice, new Creature("Bear", "{1}{G}", 2, 2));
        string Fingerprint() => StateFingerprint.Of(_game.Players, _game.Services.Stack, _triggers.PendingCount);
        var before = Fingerprint();

        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 1000; i++) _triggers.EvaluateStateChangeTriggers();
        }).AtMost(0);

        Fingerprint().Should().Be(before);
    }
}
