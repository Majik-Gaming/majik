using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class SelfEntryPowerDrawInAGameTests
{
    internal const string Uprising = "Garruk's Uprising";
    internal const string Outcaster = "Beastbond Outcaster";

    [Theory]
    [InlineData(Uprising)]
    [InlineData(Outcaster)]
    public async Task RaisingPowerAfterEntryCannotCreateAMissedTrigger(string name)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var alice = game.Alice;
        var witness = TriggeredUpkeepIf.CreatureWithPower(game, alice, 3);
        TriggeredUpkeepIf.CreatureWithPower(game, game.Bob, 4);
        var before = alice.Zones.Library.GetCards().ToArray();

        game.Enter(alice, name);
        game.Services.Triggers.PendingCount.Should().Be(0, "the controller had no creature with power 4 at entry");
        witness.Counters.Add(CounterType.PlusOnePlusOne, 1);
        witness.GetEffectivePower().Should().Be(4);
        await game.ResolveAsync();

        game.Services.Stack.Count.Should().Be(0);
        alice.Zones.Library.GetCards().Should().Equal(before);
        alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Theory]
    [InlineData(Uprising, false)]
    [InlineData(Uprising, true)]
    [InlineData(Outcaster, false)]
    [InlineData(Outcaster, true)]
    public async Task AWaitingFiringRechecksItsOwnControllersCurrentWitnesses(string name, bool restore)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(),
            dave: new(Deck: ScenarioKit.Library));
        var controller = game.Players[^1];
        var witness = TriggeredUpkeepIf.CreatureWithPower(game, controller, 4);
        var other = TriggeredUpkeepIf.CreatureWithPower(game, controller, 3);
        TriggeredUpkeepIf.CreatureWithPower(game, game.Alice, 4);
        var top = controller.Zones.Library.GetCards().First();
        var countered = game.Record<TriggeredAbilityCounteredEvent>();
        game.SetTurn(controller);
        var source = (Permanent)game.Enter(controller, name);
        game.Services.Triggers.PendingCount.Should().Be(1);

        game.Script(controller).QueuePriorityAt(StepStateType.PreCombatMain, context =>
        {
            var firing = context.Stack.Top.Should().BeOfType<TriggeredAbility>().Which;
            firing.Source.Should().BeSameAs(source);
            firing.ControllerWhenTriggered.Should().BeSameAs(controller);
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
            source.Controller.Should().BeSameAs(game.Alice);
            ScenarioKit.Leave(game, witness);
            if (restore) other.Counters.Add(CounterType.PlusOnePlusOne, 1);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        game.Services.Stack.Count.Should().Be(0);
        countered.Select(item => item.Reason).Should().Equal(restore
            ? [] : [TriggeredAbilityCounteredEvent.InterveningIfFailed]);
        if (restore) controller.Zones.Hand.GetCards().Should().Equal([top]);
        else controller.Zones.Library.GetCards().First().Should().BeSameAs(top);
        game.Players.Take(3).Should().OnlyContain(player => player.Zones.Hand.Count == 0);
    }
}
