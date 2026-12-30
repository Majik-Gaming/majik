using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DragonlordAtarkaInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => name == Atarka
        ? new DragonlordAtarkaInAGameTests().AnyNumberAllowsZeroOrTheEntireFiveOnOneTarget(true)
        : new DragonlordAtarkaInAGameTests().FuryKeepsTheFriendlyTargetsShareWhenAnOpposingTargetBlinks(false),
        canPlay: name => name is Atarka or "Fury");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FuryKeepsTheFriendlyTargetsShareWhenAnOpposingTargetBlinks(bool fourSeats)
    {
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var first = (Permanent)game.Place(game.Alice, Dreadmaw);
        var second = (Permanent)game.Place(game.Bob, Dreadmaw);
        game.Script(game.Alice).QueueTargets([first, second]);
        game.Script(game.Alice).QueueDamageDivision(1, 3);
        var fury = await game.EnterAsync(game.Alice, "Fury");
        await StackPending(game);

        game.Leave(second, ZoneType.Exile);
        await game.EnterAsync(game.Bob, second);
        game.Leave(fury, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(1, first.MarkedDamage);
        Assert.Equal(0, second.MarkedDamage);
    }

    [Fact]
    public async Task FuryCopyWithNewTargetsKeepsTheAnnouncedDivision()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = (Permanent)game.Place(game.Alice, Dreadmaw);
        var second = (Permanent)game.Place(game.Bob, Dreadmaw);
        var newFirst = (Permanent)game.Place(game.Carol, Dreadmaw);
        var newSecond = (Permanent)game.Place(game.Players[^1], Dreadmaw);
        game.Script(game.Alice).QueueTargets([first, second]);
        game.Script(game.Alice).QueueDamageDivision(1, 3);
        await game.EnterAsync(game.Alice, "Fury");
        await StackPending(game);

        var stack = game.Services.Stack;
        var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        var agent = new ScriptedAgent();
        agent.QueueTargets([newFirst]);
        agent.QueueTargets([newSecond]);
        TriggeredAbility copy;
        using (game.Game.EnterScope())
            copy = Assert.IsType<TriggeredAbility>(await OntoTheStack.TryCopyTriggerAsync(stack, original,
                game.Carol, game.Services.EventBus, game.Context(game.Carol), AgentDecisions.Of(agent)));
        Assert.Equal([1, 3], copy.ChosenDamageDivision!.Select(share => share.Amount));
        Assert.Equal([newFirst, newSecond], copy.ChosenDamageDivision!.Select(share => share.Target));
        await game.ResolveAsync();

        Assert.Equal(1, first.MarkedDamage);
        Assert.Equal(3, second.MarkedDamage);
        Assert.Equal(1, newFirst.MarkedDamage);
        Assert.Equal(3, newSecond.MarkedDamage);
    }
}
