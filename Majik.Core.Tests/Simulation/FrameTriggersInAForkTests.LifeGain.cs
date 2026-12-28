using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 119.9, 603.3a: carry the gain and its controller into a waiting or announced firing.
    private sealed class LifeGainCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.LifeGain(), new EffectDef.Draw(QuantityDef.Of(1)),
            (game, _) =>
            {
                using var scope = game.Game.EnterScope();
                Fx.GainLife(game.Alice, 5);
                return Task.CompletedTask;
            });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStolenLifeGainAbilityKeepsItsAmountAndForksItsOptionalChoice(bool stacked)
    {
        using var live = Game();
        var frame = new TriggeredAbilityDef(new TriggerDef.LifeGain(), new EffectDef.Draw(QuantityDef.Of(1)))
        {
            Optional = true,
        };
        var definition = CardDefinition.Creature(Fixture, "", 2, 2).WithAbility(frame).Build();
        var source = (Permanent)live.Place(live.Alice, DefinitionBuild.Build(definition, live.Alice));
        source.ChangeController(live.Bob);
        using (live.Game.EnterScope())
        {
            Fx.GainLife(live.Alice, 2);
            Fx.GainLife(live.Bob, 5);
        }
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);

        var forkAgents = new Agents();
        var fork = Copy(live.Game, supplied: true, forkAgents);
        var childAgents = new Agents();
        var child = Copy(fork.Game, supplied: true, childAgents);
        foreach (var copy in new[] { fork, child })
        {
            Assert.True(copy.State.IsComplete);
            var firing = Assert.IsType<TriggeredAbility>(stacked
                ? copy.Game.Services.Stack.Top
                : Assert.Single(copy.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Equal(5, firing.TriggeringAmount);
            Assert.Same(copy.Game.Players[1], firing.ControllerWhenTriggered);
        }

        var accepts = forkAgents.BySeat[live.Bob.Id];
        var declines = childAgents.BySeat[live.Bob.Id];
        accepts.QueueYesNo(true);
        declines.QueueYesNo(false);
        await DriveAsync(child);
        await DriveAsync(fork);

        Assert.Single(accepts.YesNoAsked);
        Assert.Equal(accepts.YesNoAsked, declines.YesNoAsked);
        Assert.Single(fork.Game.Players[1].Zones.Hand.CardsView);
        Assert.Empty(child.Game.Players[1].Zones.Hand.CardsView);
        Assert.Equal(before, Fingerprint(live.Game));
    }
}
