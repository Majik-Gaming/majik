using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StepPlayerDrawInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheTurnDrawPrecedesBothAbilitiesWhenAnotherIsAboveTheMine(int seats)
    {
        using var game = Stocked(seats);
        var active = game.Players[^1];
        var mine = game.Place(active, Mine);
        var font = game.Place(game.Alice, "Font of Mythos");
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(active).QueuePriorityAt(StepStateType.Draw, _ =>
        {
            Assert.Equal(2, game.Services.Stack.Count);
            Assert.Same(active, Assert.Single(drawn).Player);
            Assert.Same(font, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
            return PriorityAction.Pass;
        });
        game.Script(active).QueuePriorityAt(StepStateType.Draw, _ =>
        {
            Assert.Equal(3, drawn.Count);
            Assert.Same(mine, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(active);

        Assert.Equal(4, drawn.Count);
        Assert.All(drawn, draw => Assert.Same(active, draw.Player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheSourceAndOfItsAnnouncedAbilityKeepTheStepPlayer(int seats)
    {
        using var game = Stocked(seats);
        var active = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Mine);
        game.Script(active).QueueFromPile(source);
        var copy = (Permanent)await game.EnterAsync(active, "Sculpting Steel");
        source.ChangeController(active);
        var stack = game.Services.Stack;
        game.Script(active).QueuePriorityAt(StepStateType.Draw, _ =>
        {
            Assert.Equal(2, stack.Count);
            var original = stack.TargetableOnStack().OfType<StackEntry>()
                .Single(entry => entry.Object is TriggeredAbility ability && ability.Source == source);
            var firing = Assert.IsType<TriggeredAbility>(original.Object);
            Assert.Same(active, firing.Controller);
            Assert.Same(active, firing.TriggeringPlayer);
            Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, original, game.Alice, game.Services.EventBus));
            game.Leave(copy, ZoneType.Exile);
            source.ChangeController(game.Alice);
            return PriorityAction.Pass;
        });
        var drawn = game.Record<CardDrawnEvent>();
        await game.RunTurnAsync(active);
        Assert.Equal(4, drawn.Count);
        Assert.All(drawn, draw => Assert.Same(active, draw.Player));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task APhasedMineUsesItsSnapshotOnlyForAnExistingFiring(bool beforeStep, int expected)
    {
        using var game = Stocked(4);
        var active = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Mine);
        var original = source.Ref;
        game.Script(active).QueuePriorityAt(beforeStep ? StepStateType.Upkeep : StepStateType.Draw, _ =>
        {
            PhaseGroups.Apply([source], []);
            Assert.False(source.IsPresentOnBattlefield);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(active);

        Assert.Equal(original, source.Ref);
        Assert.Equal(expected, active.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task EachDrawStepProducesOneFiringPerPresentSource(int sources)
    {
        using var game = Stocked(4);
        var active = game.Players[^1];
        for (var i = 0; i < sources; i++)
        {
            game.Place(game.Alice, Mine);
            game.Place(active, "Island", ZoneType.Library);
            game.Place(active, "Island", ZoneType.Library);
        }
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        game.SetTurn(active);
        await game.BeginStepAsync(StepStateType.Draw);
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        await game.BeginStepAsync(StepStateType.Draw);
        Assert.Equal(2 * sources, fired.Count);
        Assert.Equal(2 * sources, drawn.Count);
        Assert.All(drawn, draw => Assert.Same(active, draw.Player));
    }
}
