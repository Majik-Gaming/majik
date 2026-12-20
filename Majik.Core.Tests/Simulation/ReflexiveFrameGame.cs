using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

// A resolution-created frame must enter the same program, pending and stack routes as a printed frame.
internal static class ReflexiveFrameGame
{
    internal static async Task<(Permanent Source, TriggeredAbility Firing)> PayAndCreateAsync(TestGame game)
    {
        var source = (Permanent)game.Place(game.Alice, "Leyline Tyrant");
        var sourceRef = source.Ref;
        Assert.All(source.Abilities.OfType<TriggeredAbility>(), ability => Assert.False(ability.IsReflexive));
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueX(2);
        game.Leave(source, ZoneType.Graveyard);

        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());

        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.True(game.Services.Stack.IsEmpty);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.True(firing.IsReflexive);
        var program = Assert.IsType<TriggerProgram.FrameProgram>(firing.Program);
        Assert.IsType<TriggerDef.Reflexive>(program.Frame.When);
        Assert.Same(source, firing.Source);
        Assert.Equal(sourceRef, firing.SourceObject);
        Assert.Same(game.Alice, firing.ControllerWhenTriggered);
        return (source, firing);
    }
}
