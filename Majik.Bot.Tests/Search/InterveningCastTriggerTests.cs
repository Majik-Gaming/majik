using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

public sealed class InterveningCastTriggerTests
{
    [Fact]
    public void AFullPostGivesAnEmptySpellNoCastTriggerValue()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        game.Place(game.Alice, "Grizzly Bears");
        var post = (Permanent)game.Place(game.Alice, "Adaptive Training Post");
        post.Counters.Add(CounterType.Charge, 2);
        var empty = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        var context = game.Context(game.Alice);
        Assert.True(EmptySpellRule.HasCastTrigger(game.Alice));
        Assert.False(EmptySpellRule.DoesNothing(context, game.Alice, empty, free: false));
        post.Counters.Add(CounterType.Charge);
        Assert.False(EmptySpellRule.HasCastTrigger(game.Alice));
        Assert.True(EmptySpellRule.DoesNothing(context, game.Alice, empty, free: false));
    }
}
