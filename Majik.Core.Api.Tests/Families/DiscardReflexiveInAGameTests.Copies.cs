using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscardReflexiveInAGameTests
{
    [Fact]
    public async Task BothActivationsDiscardAndOnlyTheCopiedTriggerChangesTargets()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var source = Install(game);
        var first = (Permanent)game.Place(game.Alice, "Sol Ring");
        var second = (Permanent)game.Place(game.Bob, "Mind Stone");
        var third = (Permanent)game.Place(game.Carol, "Ornithopter");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueFromHand(shock);
        game.Script(game.Alice).QueueFromHand(bolt);
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueueTargets([second]);
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        var stack = game.Services.Stack;
        using (game.Game.EnterScope())
            OntoTheStack.CopyActivation(stack, (StackActivation)stack.Top!, game.Alice, game.Services.EventBus);

        await ResolveActivation(game);
        await CounterAbilityGame.PutPending(game, game.Alice);
        using (game.Game.EnterScope())
        {
            var original = new StackEntry(stack.Top!, stack.TopEntryId!.Value);
            var retarget = new ScriptedAgent();
            retarget.QueueTargets([third]);
            var copy = await OntoTheStack.CopyTriggeredModeAsync(stack, original, game.Carol, game.Services.EventBus,
                game.Context(game.Carol), AgentDecisions.Of(retarget));
            copy.Controller.Should().BeSameAs(game.Carol);
            copy.SourceObject.Should().Be(source.Ref);
        }

        await game.ResolveAsync();

        discards.Select(discard => discard.Card).Should().Equal(shock, bolt);
        foreach (var artifact in new[] { first, second, third })
            artifact.Counters.Count(CounterType.Charge).Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForkAndNestedForkResolveThePendingOrStackedFiring(bool stacked)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var source = Install(game);
        var target = (Permanent)game.Place(game.Alice, "Sol Ring");
        var other = (Permanent)game.Place(game.Alice, "Mind Stone");
        var discard = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(discard);
        game.Script(game.Alice).QueueTargets([target]);
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await ResolveActivation(game);
        if (stacked) await CounterAbilityGame.PutPending(game, game.Alice);
        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        foreach (var copy in new[] { nested, fork })
        {
            copy.State.IsComplete.Should().BeTrue();
            using (copy.Driver.Open())
                await copy.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            var picked = stacked ? target : other;
            var unpicked = stacked ? other : target;
            ((Permanent)copy.State.CardMap[picked.InstanceId]).Counters.Count(CounterType.Charge).Should().Be(2);
            ((Permanent)copy.State.CardMap[unpicked.InstanceId]).Counters.Count(CounterType.Charge).Should().Be(0);
            target.Counters.Count(CounterType.Charge).Should().Be(0);
            other.Counters.Count(CounterType.Charge).Should().Be(0);
        }
        await game.ResolveAsync();
        target.Counters.Count(CounterType.Charge).Should().Be(2);
        other.Counters.Count(CounterType.Charge).Should().Be(0);

        SandboxGame Fork(Majik.Core.Game.Game basis)
        {
            var seat = new ScriptedAgent { PlainAnswers = true };
            var copy = SandboxGame.From(basis.Players, new GameRandom(24),
                p => p.Id == game.Alice.Id ? seat : new ScriptedAgent { PlainAnswers = true },
                basis.Services.Stack, basis.Services.TurnState, basis.Services.Cards);
            if (!stacked) seat.QueueTargets([copy.State.CardMap[other.InstanceId]]);
            return copy;
        }
    }
}
